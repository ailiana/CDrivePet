using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CDrivePet
{
    internal sealed class RunReport
    {
        public int Examined, Removed, Skipped, Busy, Inaccessible;
        public long EligibleBytes, RemovedBytes;
        public bool ScanOnly, Cancelled;
        public string Failure;
        public DateTime Started=DateTime.Now;
        public readonly List<Target> Targets=new List<Target>();
        public readonly Dictionary<string,long> Totals=new Dictionary<string,long>();
        public string Summary(){
            var b=new StringBuilder();
            b.AppendLine(Started.ToString("yyyy-MM-dd HH:mm") + (ScanOnly?"   仅扫描":"   扫描并清理"));
            b.AppendLine("检查了 "+Examined.ToString("N0")+" 个文件，匹配 "+Targets.Count.ToString("N0")+" 个");
            b.AppendLine("符合清理条件    "+Units.Size(EligibleBytes));
            if(!ScanOnly)b.AppendLine("已删除 "+Removed.ToString("N0")+" 个文件    "+Units.Size(RemovedBytes));
            foreach(var pair in Totals)b.AppendLine("    "+pair.Key+"    "+Units.Size(pair.Value));
            if(Busy>0)b.AppendLine("已跳过 "+Busy+" 组运行中应用的缓存");
            if(Skipped+Inaccessible>0)b.AppendLine("受保护、占用或无法访问    "+(Skipped+Inaccessible)+" 项");
            if(Cancelled)b.AppendLine("操作已停止，已删除的文件不会恢复。");
            if(Failure!=null)b.AppendLine(Failure);
            b.AppendLine("C 盘当前可用    "+Units.Free());
            b.Append("统计按文件大小计算，磁盘可用空间还会受到其他程序影响。");
            return b.ToString();
        }
    }
    internal static class Units
    {
        internal static string Size(long n){
            double v=n; int k=0;
            while(v>=1024 && k<4){v/=1024;k++;}
            return v.ToString(k==0?"0":"0.##")+" "+new[]{"B","KiB","MiB","GiB","TiB"}[k];
        }
        internal static string Free(){try{return Size(new DriveInfo("C").AvailableFreeSpace);}catch{return "未知";}}
    }
    internal sealed class Target
    {
        internal string Path;internal Rule Rule;internal Native.Info Info;
        public long Length {get{return ((long)Info.SizeHigh<<32)|Info.SizeLow;}}
    }
    internal sealed class Rule
    {
        internal string Name,Root;
        internal string[] Processes;
        internal int Depth;
        internal long Cutoff;
        internal Regex Match;
        internal Rule(string name,string dir,int days,string pattern,int depth,string[] processes){
            Name=name; Root=Path.GetFullPath(dir); Depth=depth;
            Processes=processes; Cutoff=DateTime.UtcNow.AddDays(-days).ToFileTimeUtc();
            Match=new Regex(@"\A(?:"+pattern+@")\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
    }
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Info {
            public uint Attributes,CreateLow,CreateHigh,AccessLow,AccessHigh,WriteLow,WriteHigh,Volume,SizeHigh,SizeLow,Links,IdHigh,IdLow;
            public long Written {get{return ((long)WriteHigh<<32)|WriteLow;}}
            public long Created {get{return ((long)CreateHigh<<32)|CreateLow;}}
            public bool Same(Info b){
                return IdHigh==b.IdHigh&&IdLow==b.IdLow&&Volume==b.Volume&&Created==b.Created&&Written==b.Written&&SizeHigh==b.SizeHigh&&SizeLow==b.SizeLow;
            }
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFileW(string name,uint access,uint share,IntPtr security,uint open,uint flags,IntPtr template);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern uint GetFinalPathNameByHandleW(SafeFileHandle file,StringBuilder path,uint capacity,uint flags);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle h,out Info i);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle h,int cls,ref int info,uint len);

        internal const FileAttributes Forbidden = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.ReadOnly |
            FileAttributes.Offline | FileAttributes.Hidden | FileAttributes.Directory | FileAttributes.Encrypted | (FileAttributes)0x440000;
        // The exclusive handle inspected below is also the one marked for deletion.
        // Replacing the path cannot redirect deletion to an unchecked file.
        internal static bool Check(Target target,bool remove){
            string path=target.Path;
            if(!path.StartsWith(target.Rule.Root+@"\",StringComparison.OrdinalIgnoreCase)||
               !target.Rule.Match.IsMatch(Path.GetFileName(path)) || !Cleaner.PlainPath(Path.GetDirectoryName(path)))return false;
            using(var file=CreateFileW(path,remove?0x10080U:0x80U,remove?0U:7U,IntPtr.Zero,3,0x00200000U,IntPtr.Zero)){
                if(file.IsInvalid)return false;
                var buf=new StringBuilder(1024);
                var len=GetFinalPathNameByHandleW(file,buf,(uint)buf.Capacity,0);
                if(len==0||len>=buf.Capacity||!String.Equals(buf.ToString(),@"\\?\"+path,StringComparison.OrdinalIgnoreCase))return false;
                Info i;
                if(!GetFileInformationByHandle(file,out i) || i.Links!=1 || ((FileAttributes)i.Attributes&Forbidden)!=0 ||
                    i.Created>=target.Rule.Cutoff||i.Written>=target.Rule.Cutoff||i.Created<=0||i.Written<=0)return false;
                if(!remove){target.Info=i;return true;}
                if(!target.Info.Same(i))return false;
                int delete=1;
                return SetFileInformationByHandle(file,4,ref delete,4);
            }
        }
    }

    internal sealed class Cleaner
    {
        readonly List<Rule> rules=new List<Rule>();
        readonly RunReport report;
        readonly CancellationToken stop;
        readonly Action<string,double,int,long> progress;
        readonly string local,roam;
        readonly HashSet<string> busyGroups=new HashSet<string>();
        static readonly string[] NoApp=new string[0];
        static readonly string[] Node={"node","pnpm","npm"};
        const string Web=@"[0-9a-f]{16}_[01s]";
        internal Cleaner(RunReport r,CancellationToken token,Action<string,double,int,long> notify){
            report=r; stop=token;progress=notify;
            local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            roam=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string user=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if(!user.StartsWith(@"C:\Users\",StringComparison.OrdinalIgnoreCase) ||
               !String.Equals(local,Path.Combine(user,@"AppData\Local"),StringComparison.OrdinalIgnoreCase) || !PlainPath(local))
                throw new IOException("未找到 C 盘本地用户缓存目录。");
            if(!String.Equals(roam,Path.Combine(user,@"AppData\Roaming"),StringComparison.OrdinalIgnoreCase)||!PlainPath(roam))roam=null;
            Register();
        }
#if TEST
        internal Cleaner(string root,RunReport r,CancellationToken token,Action<string,double,int,long> notify){
            string anchor=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixtures"));
            if(!String.Equals(Path.GetFullPath(root),anchor,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException();
            local=Path.Combine(root,"Local");roam=Path.Combine(root,"Roaming");
            report=r;stop=token;progress=notify;Register();
        }
#endif
        internal static bool PlainPath(string path){
            try{
                if(!String.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase))return false;
                for(var p=new DirectoryInfo(path);p!=null;p=p.Parent)
                    if(!p.Exists || (p.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return false;
                return true;
            }catch{return false;}
        }
        static HashSet<string> Active(){
            var result=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var p in Process.GetProcesses()){
                try{result.Add(p.ProcessName);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                finally{p.Dispose();}
            }
            return result;
        }
        void Add(string name,string dir,int days,string pattern,int depth=0,params string[] processes){
            rules.Add(new Rule(name,dir,days,pattern,depth,processes??NoApp));
        }
        void WebCache(string dir,string app){
            foreach(string sub in new[]{@"Cache\Cache_Data",@"Code Cache\js",@"Code Cache\wasm"})
                Add("网页缓存",Path.Combine(dir,sub),30,Web,0,app);
        }
        void Register(){
            // Deliberately non-recursive. Temp can contain projects, exports, recovery
            // documents and complete databases. Only generated scratch names qualify.
            Add("临时文件",Path.Combine(local,"Temp"),7,@"(?:\{?[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}\}?|(?:tmp|~DF)[0-9a-f]{3,16}|[0-9a-f]{16,64})\.tmp");
            Add("图形缓存",Path.Combine(local,"D3DSCache"),30,@"[0-9a-f_-]{8,}\.(?:bin|idx|cache)",1);
            foreach(string dir in new[]{@"AMD\DXCache",@"AMD\GLCache",@"AMD\VkCache",@"NVIDIA\DXCache",@"NVIDIA\GLCache"})
                Add("图形缓存",Path.Combine(local,dir),30,@"[0-9a-f_-]{8,}\.(?:bin|idx|toc)",2);
            foreach(string dir in new[]{@"pip\Cache\http",@"pip\Cache\http-v2"})
                Add("下载缓存",Path.Combine(local,dir),30,@"[0-9a-f]{56}(?:\.body)?",5,"pip","pip3","python","pythonw","py");
            Add("下载缓存",Path.Combine(local,@"pnpm-cache\metadata-v1.3\registry.npmjs.org"),60,@"[a-z0-9_@.-]+\.json",1,Node);
            Add("下载缓存",Path.Combine(local,@"ffmpeg-static-nodejs\Cache"),60,@"[0-9a-f]{128}\.(?:json|body)",0,Node);
            if(roam!=null)
                foreach(string app in new[]{"Code","Postman","Antigravity","CocosCreator","apifox","Mailspring","Discord"})
                    WebCache(Path.Combine(roam,app),app);
            foreach(string app in new[]{"chrome","msedge"}){
                string browser=Path.Combine(local,app=="chrome"?@"Google\Chrome\User Data":@"Microsoft\Edge\User Data");
                if(!PlainPath(browser))continue;
                try{
                    foreach(string p in Directory.EnumerateDirectories(browser)){
                        if(Regex.IsMatch(Path.GetFileName(p),@"^(Default|Profile [0-9]+)$")) WebCache(p,app);
                    }
                } catch(IOException){report.Inaccessible++;}catch(UnauthorizedAccessException){report.Inaccessible++;}
            }
        }
        bool IsBusy(Rule rule,HashSet<string> apps){
            if(rule.Processes.Any(apps.Contains)){busyGroups.Add(rule.Processes[0]);report.Busy=busyGroups.Count;return true;}
            return false;
        }
        void Walk(Rule rule,string dir,int depth){
            stop.ThrowIfCancellationRequested();
            if(!Directory.Exists(dir))return;
            if(!PlainPath(dir)){report.Inaccessible++;return;}
            try{
                foreach(var e in new DirectoryInfo(dir).EnumerateFileSystemInfos()){
                    stop.ThrowIfCancellationRequested();
                    if((e.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System))!=0)continue;
                    if((e.Attributes&FileAttributes.Directory)!=0){
                        if(depth>0 && e.Name.TrimEnd(' ','.')==e.Name)Walk(rule,e.FullName,depth-1);
                        continue;
                    }
                    report.Examined++;
                    if((e.Attributes&Native.Forbidden)!=0||!rule.Match.IsMatch(e.Name)||
                       e.LastWriteTimeUtc.ToFileTimeUtc()>=rule.Cutoff||e.CreationTimeUtc.ToFileTimeUtc()>=rule.Cutoff)continue;
                    var candidate=new Target{Path=e.FullName,Rule=rule};
                    if(!Native.Check(candidate,false)){report.Skipped++;continue;}
                    report.Targets.Add(candidate);report.EligibleBytes+=candidate.Length;
                }
            }catch(IOException){report.Inaccessible++;}catch(UnauthorizedAccessException){report.Inaccessible++;}
        }
        internal void Scan(){
            var active=Active();
            for(int i=0;i<rules.Count;i++){
                stop.ThrowIfCancellationRequested();var r=rules[i];
                if(!IsBusy(r,active))Walk(r,r.Root,r.Depth);
                progress(r.Name,(double)(i+1)/rules.Count,report.Examined,report.EligibleBytes);
            }
        }
        internal void Clean(Action<int,int> beforeItem=null){
            if(report.ScanOnly)throw new InvalidOperationException("仅扫描模式无法删除文件。");
            Rule previous=null;HashSet<string> apps=null;
            var watch=Stopwatch.StartNew();
            for(int i=0;i<report.Targets.Count;i++){
                stop.ThrowIfCancellationRequested();
                if(beforeItem!=null)beforeItem(i,report.Targets.Count);
                stop.ThrowIfCancellationRequested();
                Target t=report.Targets[i];
                if(t.Rule.Processes.Length>0&&(previous!=t.Rule||watch.ElapsedMilliseconds>800)){apps=Active();watch.Restart();}
                previous=t.Rule;
                try{
                    if((t.Rule.Processes.Length>0&&IsBusy(t.Rule,apps)) || !Native.Check(t,true))report.Skipped++;
                    else{
                        report.Removed++;report.RemovedBytes+=t.Length;
                        long prior;report.Totals.TryGetValue(t.Rule.Name,out prior);report.Totals[t.Rule.Name]=prior+t.Length;
                    }
                }catch(IOException){report.Skipped++;}catch(UnauthorizedAccessException){report.Skipped++;}
                if(i%Math.Max(1,report.Targets.Count/85)==0||i==report.Targets.Count-1)progress(t.Rule.Name,(double)(i+1)/report.Targets.Count,report.Removed,report.RemovedBytes);
            }
        }
    }
}
