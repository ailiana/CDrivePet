using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Interop;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

[assembly: AssemblyTitle("C 盘清理桌宠")]
[assembly: AssemblyProduct("CDrivePet")]
[assembly: AssemblyDescription("单击清理 C 盘的本地桌面机器人")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace CDrivePet
{
    internal static class Program
    {
        [STAThread] static void Main(){
            bool first;
            using(var instance=new Mutex(true,@"Local\CDrivePet.Robot.9D64B5",out first))
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CDrivePet.Show.9D64B5")){
                if(!first){show.Set();return;}
                try{
                    var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
                    app.Run(new PetWindow(show));
                }catch(Exception ex){
                    MessageBox.Show("桌宠运行遇到问题。\n"+ex.GetBaseException().Message,"C 盘清理桌宠",MessageBoxButton.OK,MessageBoxImage.Warning);
                }finally{instance.ReleaseMutex();}
            }
        }
    }
    internal sealed class PetWindow:Window
    {
        readonly PetView view=new PetView();
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly EventWaitHandle reopen;
        readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Background);
        readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
        readonly Forms.ContextMenuStrip menu=new Forms.ContextMenuStrip();
        readonly Drawing.Icon icon;
        readonly string preferences=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"pet.ini");
        readonly double dpi=SystemParameters.PrimaryScreenWidth>0?Forms.Screen.PrimaryScreen.Bounds.Width/SystemParameters.PrimaryScreenWidth:1;
        readonly double[] sizes={0.8,1,1.25};
        int scale=1;
        double startX,startY,homeX,homeY,greetUntil=7,stageStart,hideAt,phaseStart;
        Drawing.Point down;
        bool held,moved,exiting,dialog;
        Mode pressedState;
        CancellationTokenSource cancel;
        RunReport last;
        bool Running{get{return cancel!=null;}}
        double Now{get{return clock.Elapsed.TotalSeconds;}}
        double Zoom{get{return sizes[scale];}}
        internal PetWindow(EventWaitHandle restore){
            reopen=restore;
            Title="C 盘清理桌宠";
            WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
            AllowsTransparency=true;Background=Brushes.Transparent;
            Topmost=true;ShowInTaskbar=false;ShowActivated=false;
            WindowStartupLocation=WindowStartupLocation.Manual;
            UseLayoutRounding=true;SnapsToDevicePixels=true;
            var host=new System.Windows.Controls.Viewbox{Stretch=Stretch.Fill,Child=view};
            Content=host;
            var primary=Forms.Screen.PrimaryScreen.WorkingArea;
            homeX=primary.Right/dpi-PetView.PetWidth-22;homeY=primary.Bottom/dpi-PetView.PetHeight-4;
#if !TEST
            ReadPosition();
#endif
            Position(false);
            icon=Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location)??Drawing.SystemIcons.Application;
            menu.Font=new Drawing.Font("Microsoft YaHei UI",9);
            menu.ShowImageMargin=false;menu.ShowCheckMargin=true;
            menu.Opening+=(s,e)=>{e.Cancel=false;MakeMenu();};
            MakeMenu();
            tray.Icon=icon;tray.Text="C 盘清理桌宠 · 单击显示，右键菜单";tray.ContextMenuStrip=menu;
            tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)Restore();};
#if !TEST
            tray.Visible=true;
#endif
            MouseLeftButtonDown+=Press;MouseMove+=MovePet;MouseLeftButtonUp+=Release;
            LostMouseCapture+=(s,e)=>{held=false;};
            MouseRightButtonUp+=(s,e)=>{
                if(held)return;
                Activate();menu.Show(Forms.Cursor.Position);e.Handled=true;
            };
            PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Escape){if(Running)Stop();else if(view.State==Mode.Done)Collapse();}
            };
            Closed+=(s,e)=>{
                exiting=true;if(cancel!=null)cancel.Cancel();
                timer.Stop();tray.Visible=false;tray.Dispose();menu.Dispose();icon.Dispose();
            };
            timer.Tick+=(s,e)=>Tick();
            timer.Interval=TimeSpan.FromMilliseconds(64);timer.Start();
        }
        void ReadPosition(){
            try{
                var v=File.ReadAllLines(preferences);
                if(v.Length!=4)return;
                double x=double.Parse(v[0],CultureInfo.InvariantCulture),y=double.Parse(v[1],CultureInfo.InvariantCulture);
                int n=int.Parse(v[2]);bool top=bool.Parse(v[3]);
                if(!(Math.Abs(x)<200000&&Math.Abs(y)<200000)||n<0||n>=sizes.Length)return;
                scale=n;Topmost=top;homeX=x;homeY=y;
            }catch{}
        }
        void Persist(){
#if !TEST
            try{
                if(File.Exists(preferences)&&(File.GetAttributes(preferences)&FileAttributes.ReparsePoint)!=0)return;
                File.WriteAllLines(preferences,new[]{homeX.ToString("R",CultureInfo.InvariantCulture),homeY.ToString("R",CultureInfo.InvariantCulture),scale.ToString(),Topmost.ToString()});
            }catch{}
#endif
        }
        void Fit(double x,double y,Forms.Screen screen){
            var area=screen.WorkingArea;
            Left=Math.Max(area.Left/dpi,Math.Min(x,area.Right/dpi-Width));
            Top=Math.Max(area.Top/dpi,Math.Min(y,area.Bottom/dpi-Height));
        }
        void Position(bool expanded){
            view.Width=expanded?PetView.PanelWidth:PetView.PetWidth;
            view.Height=expanded?PetView.PanelHeight:PetView.PetHeight;
            Width=view.Width*Zoom;Height=view.Height*Zoom;
            var display=Forms.Screen.FromPoint(new Drawing.Point((int)((homeX+95*Zoom)*dpi),(int)((homeY+110*Zoom)*dpi)));
            Fit(homeX-(expanded?174*Zoom:0),homeY-(expanded?4*Zoom:0),display);
            if(!expanded){homeX=Left;homeY=Top;}
            view.InvalidateVisual();
        }
        void Press(object sender,MouseButtonEventArgs e){
            if(e.ChangedButton!=MouseButton.Left || menu.Visible || dialog || e.ClickCount>1)return;
            down=Forms.Cursor.Position;startX=Left;startY=Top;
            pressedState=view.State;held=true;moved=false;CaptureMouse();e.Handled=true;
        }
        void MovePet(object sender,MouseEventArgs e){
            if(!held||e.LeftButton!=MouseButtonState.Pressed)return;
            var here=Forms.Cursor.Position;
            double x=(here.X-down.X)/dpi,y=(here.Y-down.Y)/dpi;
            if(!moved&&Math.Abs(x)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(y)<SystemParameters.MinimumVerticalDragDistance)return;
            moved=true;Fit(startX+x,startY+y,Forms.Screen.FromPoint(here));
        }
        void Release(object sender,MouseButtonEventArgs e){
            if(!held)return;
            var hit=e.GetPosition(view);
            bool drag=moved;
            held=false;ReleaseMouseCapture();e.Handled=true;
            if(drag){
                bool expanded=view.State!=Mode.Idle;
                homeX=Left+(expanded?174*Zoom:0);homeY=Top+(expanded?4*Zoom:0);Persist();return;
            }
            if(pressedState!=view.State&&!(pressedState!=Mode.Idle&&Running))return;
            if(hit.X<0||hit.Y<0||hit.X>view.Width||hit.Y>view.Height)return;
            if(view.State==Mode.Idle){Start(false);return;}
            if(hit.Y<48&&hit.X>=299){if(Running)Stop();else Collapse();return;}
            if(view.State==Mode.Done){if(hit.Y<48&&hit.X>=240)Details();else Collapse();}
        }
        void Tick(){
            if(reopen.WaitOne(0))Restore();
            int ms=!IsVisible?350:view.State==Mode.Idle?70:34;
            if((int)timer.Interval.TotalMilliseconds!=ms)timer.Interval=TimeSpan.FromMilliseconds(ms);
            if(!IsVisible)return;
            view.Time=Now;
            view.Greeting=Now<greetUntil;
            double t=Now-stageStart;
            switch(view.State){
                case Mode.Scanning:view.Phase=t%2.35;break;
                case Mode.Preparing:view.Phase=2.36+Math.Min(3.25,t*1.55);break;
                case Mode.Cleaning:view.Phase=phaseStart+Math.Min(9.73-phaseStart,t*1.8);break;
                case Mode.Done:
                    view.Phase=view.Positive?10.15+(.65+.65*Math.Sin(t*2)):1.8;
                    if(Now>hideAt&&!held&&!menu.Visible&&!dialog)Collapse();
                    break;
            }
            view.InvalidateVisual();
        }
        void Restore(){
            if(exiting)return;
            if(view.State==Mode.Done&&Now>hideAt)Collapse();
            Position(view.State!=Mode.Idle);Show();
            bool pinned=Topmost;Topmost=true;Topmost=pinned;
            greetUntil=Now+4;
        }
        void Collapse(){
            if(Running)return;
            view.State=Mode.Idle;Position(false);greetUntil=0;
        }
        void Item(string title,Action action,bool enabled=true,bool check=false){
            var item=new Forms.ToolStripMenuItem(title){Enabled=enabled,Checked=check};
            item.Click+=(s,e)=>action();menu.Items.Add(item);
        }
        void MakeMenu(){
            while(menu.Items.Count>0){var old=menu.Items[0];menu.Items.RemoveAt(0);old.Dispose();}
            if(!IsVisible)Item("显示桌宠",Restore);
            if(Running)Item("停止本次操作",Stop);
            else{
                Item("扫描并清理 C 盘",()=>Start(false));
                Item("只扫描，不清理",()=>Start(true));
            }
            Item("查看上次结果",Details,last!=null);
            menu.Items.Add(new Forms.ToolStripSeparator());
            Item("总在最前",()=>{Topmost=!Topmost;Persist();},true,Topmost);
            var size=new Forms.ToolStripMenuItem("桌宠大小");
            for(int i=0;i<sizes.Length;i++){
                int n=i;var item=new Forms.ToolStripMenuItem(new[]{"小","标准","大"}[i]){Checked=scale==i};
                item.Click+=(s,e)=>{
                    homeX+=PetView.PetWidth*(Zoom-sizes[n]);homeY+=PetView.PetHeight*(Zoom-sizes[n]);
                    scale=n;Position(view.State!=Mode.Idle);Persist();
                };size.DropDownItems.Add(item);
            }
            menu.Items.Add(size);
            if(IsVisible)Item("隐藏到托盘",()=>Hide());
            menu.Items.Add(new Forms.ToolStripSeparator());
            Item("打开项目文件夹",()=>Process.Start(new ProcessStartInfo(AppDomain.CurrentDomain.BaseDirectory){UseShellExecute=true}));
            Item("退出桌宠",()=>{if(Running)Stop();Close();});
        }
        void Details(){
            if(last==null)return;
            dialog=true;
            try{
                if(!IsVisible)Restore();
                MessageBox.Show(this,last.Summary(),"C 盘清理桌宠 · 上次结果",MessageBoxButton.OK,MessageBoxImage.Information);
            }finally{dialog=false;hideAt=Now+4;}
        }
        void Stop(){
            if(cancel==null)return;
            cancel.Cancel();view.Title="正在停止";view.Line="不再处理下一项";
        }
        void Stage(Mode next,string title,string message){
            view.State=next;view.Title=title;view.Line=message;view.Progress=0;stageStart=Now;
            view.InvalidateVisual();
        }
        static void DelayUntil(Stopwatch clock,int ms,CancellationToken token){
            int left=ms-(int)clock.ElapsedMilliseconds;
            if(left>0)token.WaitHandle.WaitOne(left);
            token.ThrowIfCancellationRequested();
        }
        async void Start(bool preview){
            if(Running||exiting)return;
            var r=new RunReport{ScanOnly=preview};
            var work=new CancellationTokenSource();cancel=work;
            CancellationToken token=work.Token;
            if(!IsVisible)Show();
            Stage(Mode.Scanning,preview?"仅扫描 C 盘":"正在扫描 C 盘","检查临时文件和应用缓存");
            view.Phase=0;view.Positive=true;Position(true);
            try{
                bool deleting=false;
                var watch=Stopwatch.StartNew();
                Action<string,double,int,long> notify=(category,percent,number,bytes)=>{
                    // Use the measured fraction of enumerated rules or processed targets.
                    // Pace tiny workloads so each visible phase is readable.
                    if(!deleting)DelayUntil(watch,(int)(2250*percent),token);
                    bool cleaning=deleting;
                    string line=cleaning?"已清理 "+number.ToString("N0")+" 项 · "+Units.Size(bytes):
                        category+" · 已检查 "+number.ToString("N0")+" 项";
                    Dispatcher.BeginInvoke(new Action(()=>{
                        if(cancel!=work||token.IsCancellationRequested)return;
                        if((cleaning&&view.State==Mode.Cleaning)||(!cleaning&&view.State==Mode.Scanning)){
                            view.Progress=percent;view.Line=line;
                        }
                    }));
                };
                Cleaner cleaner=null;
                await Task.Run(()=>{
#if TEST
                    string fixtures=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixtures");
                    cleaner=new Cleaner(fixtures,r,token,notify);
#else
                    cleaner=new Cleaner(r,token,notify);
#endif
                    cleaner.Scan();
                });
                token.ThrowIfCancellationRequested();
                if(!preview && r.Targets.Count>0){
                    Stage(Mode.Preparing,"找到 "+r.Targets.Count.ToString("N0")+" 项","可清理 "+Units.Size(r.EligibleBytes)+" · 点右上角 × 取消");
                    await Task.Delay(2100,token);
                    token.ThrowIfCancellationRequested();
                    phaseStart=5.6;deleting=true;
                    Stage(Mode.Cleaning,"正在清理","清理前再次检查文件状态");
                    watch.Restart();
                    await Task.Run(()=>cleaner.Clean((index,total)=>{
                        DelayUntil(watch,(int)(2150.0*(index+1)/total),token);
                    }));
                }
            }catch(OperationCanceledException){r.Cancelled=r.Removed<r.Targets.Count||view.State==Mode.Scanning;}
            catch(Exception){r.Failure="部分路径不可访问，已停止本次操作。";}
            finally{work.Dispose();cancel=null;}
            if(exiting)return;
            last=r;
            string free=" · C 盘可用 "+Units.Free();
            string head,line2;
            if(r.Failure!=null){head="操作未完成";line2="请点击详情查看本次结果";}
            else if(r.Cancelled){head="已停止";line2=r.Removed==0?"没有删除文件":"已清理 "+Units.Size(r.RemovedBytes)+free;}
            else if(preview){head="扫描完成";line2="可清理 "+Units.Size(r.EligibleBytes)+" · 未删除文件";}
            else if(r.Targets.Count==0){head="未发现可清理项";line2="已检查 "+r.Examined.ToString("N0")+" 项"+free;}
            else if(r.Removed==0){head="已跳过占用项";line2="没有删除文件"+free;}
            else{head="清理完成";line2="已清理 "+Units.Size(r.RemovedBytes)+free;}
            view.Positive=!r.Cancelled&&r.Failure==null;view.Progress=1;
            Stage(Mode.Done,head,line2);hideAt=Now+6.5;
        }
    }
}
