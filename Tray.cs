using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed class Card : Form
{
    internal Build Job;
    internal bool Muted;
    readonly float scale;
    readonly System.Windows.Forms.Timer pulse=new System.Windows.Forms.Timer { Interval=40 };
    readonly Font title, small, percent;
    static readonly Color Mint=Color.FromArgb(96,232,194), Dim=Color.FromArgb(166,180,197);
    internal Card(Build job)
    {
        Job=job;
        FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false; TopMost=true; StartPosition=FormStartPosition.Manual;
        DoubleBuffered=true; BackColor=Color.FromArgb(24,30,40);
        using (var g=CreateGraphics()) scale=g.DpiX/96f;
        ClientSize=new Size(S(308),S(94));
        title=new Font("Segoe UI",S(14),FontStyle.Bold,GraphicsUnit.Pixel);
        small=new Font("Microsoft YaHei UI",S(12),FontStyle.Regular,GraphicsUnit.Pixel);
        percent=new Font("Segoe UI",S(16),FontStyle.Bold,GraphicsUnit.Pixel);
        using(var path=Round(0,0,308,94,12)) Region=new Region(path);
        Text="UE Build Monitor";
        pulse.Tick+=(s,e)=>Invalidate(new Rectangle(S(14),S(35),S(280),S(7)));
    }
    int S(float n) { return (int)Math.Round(n*scale); }
    GraphicsPath Round(float x,float y,float w,float h,float radius)
    {
        var p=new GraphicsPath();
        float d=radius*2;
        p.AddArc(S(x),S(y),S(d),S(d),180,90);
        p.AddArc(S(x+w-d),S(y),S(d),S(d),270,90);
        p.AddArc(S(x+w-d),S(y+h-d),S(d),S(d),0,90);
        p.AddArc(S(x),S(y+h-d),S(d),S(d),90,90);
        p.CloseFigure(); return p;
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var cp=base.CreateParams; cp.ExStyle|=0x08000080; return cp; } }
    protected override void OnMouseMove(MouseEventArgs e) { Cursor=e.X>S(278) && e.Y<S(34)?Cursors.Hand:Cursors.Default; }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if(e.Button==MouseButtons.Left && e.X>S(278) && e.Y<S(34)) { Muted=true; pulse.Stop(); Hide(); }
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e) { if(e.X<S(278)) Open(Job.Log); }
    internal static void Open(string file)
    {
        if (file!=null && File.Exists(file))
            try { Process.Start("notepad.exe","\""+file+"\""); } catch (System.ComponentModel.Win32Exception) {}
    }
    void LabelText(Graphics g,string value,Font font,Color color,int x,int y,int width,bool right)
    {
        TextRenderer.DrawText(g,value,font,new Rectangle(S(x),S(y),S(width),S(22)),color,
            TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|
            TextFormatFlags.VerticalCenter|(right?TextFormatFlags.Right:TextFormatFlags.Left));
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        pulse.Enabled=Visible && Job.Total==0 && Job.End==default(DateTime);
        var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
        bool ended=Job.End!=default(DateTime), ok=Job.Status==Result.Success;
        Color accent=!ended || ok ? Mint : Color.FromArgb(255,151,125);
        double fraction=Job.Total>0 ? (double)Job.Done/Job.Total : ok ? 1 : 0;
        using(var dot=new SolidBrush(accent)) g.FillEllipse(dot,S(15),S(16),S(7),S(7));
        LabelText(g,Job.Target,title,Color.White,29,8,178,false);
        LabelText(g,Job.Total>0 || ok ? fraction.ToString("0.#%") : "···",percent,accent,207,8,65,true);
        using(var pen=new Pen(Dim,1.35f*scale))
        {
            g.DrawLine(pen,S(285),S(16),S(292),S(23)); g.DrawLine(pen,S(292),S(16),S(285),S(23));
        }
        using(var track=Round(15,36,278,5,2.5f))
        using(var bg=new SolidBrush(Color.FromArgb(51,63,78)))
        using(var fill=new LinearGradientBrush(new Point(S(15),0),new Point(S(293),0),ended&&!ok ? Color.Orange : Color.FromArgb(77,164,247),accent))
        {
            g.FillPath(bg,track);
            g.SetClip(track);
            if(Job.Total>0 || ended) g.FillRectangle(fill,S(15),S(36),S((float)(278*fraction)),S(5));
            else g.FillRectangle(fill,S(15+(int)(211*(1+Math.Sin(Environment.TickCount/420.0))/2)),S(36),S(67),S(5));
            g.ResetClip();
        }
        LabelText(g,Ui.Detail(Job),small,Color.FromArgb(220,228,237),15,45,278,false);
        LabelText(g,Job.Total>0 ? String.Format(Job.Dispatched>0 ? Ui.T("Done {0:N0}/{1:N0}","完成 {0:N0}/{1:N0}") : "{0:N0} / {1:N0}",Job.Done,Job.Total) : "UnrealBuildTool",small,Dim,15,66,133,false);
        LabelText(g,Ui.TimeInfo(Job),small,ended?accent:Dim,147,66,146,true);
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing) { pulse.Dispose(); title.Dispose(); small.Dispose(); percent.Dispose(); }
        base.Dispose(disposing);
    }
}

internal sealed class MonitorApp : ApplicationContext
{
    readonly NotifyIcon tray=new NotifyIcon();
    readonly List<Card> cards=new List<Card>();
    readonly Detector detector=new Detector();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run", Name="UEBuildMonitor";
    readonly ToolStripMenuItem status=new ToolStripMenuItem(), auto=new ToolStripMenuItem(), open=new ToolStripMenuItem();
    readonly ToolStripMenuItem show=new ToolStripMenuItem(), quit=new ToolStripMenuItem(), language=new ToolStripMenuItem();
    readonly ToolStripMenuItem system=new ToolStripMenuItem(), english=new ToolStripMenuItem("English"), chinese=new ToolStripMenuItem("简体中文");
    string lastLog;
    int busy;

    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    MonitorApp()
    {
        Ui.Load();
        var menu=new ContextMenuStrip();
        status.Enabled=false;
        menu.Items.Add(status); menu.Items.Add(show); show.Click+=(s,e)=>Reveal();
        menu.Items.Add(open); open.Click+=(s,e)=>Card.Open(lastLog);
        menu.Items.Add(new ToolStripSeparator()); menu.Items.Add(auto);
        menu.Items.Add(language);
        language.DropDownItems.AddRange(new ToolStripItem[]{system,english,chinese});
        system.Click+=(s,e)=>ChangeLanguage("auto");
        english.Click+=(s,e)=>ChangeLanguage("en");
        chinese.Click+=(s,e)=>ChangeLanguage("zh-CN");
        menu.Items.Add(quit); quit.Click+=(s,e)=>ExitThread();
        menu.Opening+=(s,e)=>{
            open.Enabled=File.Exists(lastLog);
            auto.Checked=(string)Registry.GetValue(@"HKEY_CURRENT_USER\"+RunKey,Name,null)=="\""+Application.ExecutablePath+"\"";
        };
        auto.Click+=(s,e)=>{
            try {
                using(var key=Registry.CurrentUser.CreateSubKey(RunKey))
                    if(auto.Checked) key.DeleteValue(Name,false); else key.SetValue(Name,"\""+Application.ExecutablePath+"\"");
            } catch(Exception err) { tray.ShowBalloonTip(3000,Name,err.Message,ToolTipIcon.Warning); }
        };
        tray.ContextMenuStrip=menu; tray.Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath); tray.Visible=true;
        RefreshLabels(); tray.DoubleClick+=(s,e)=>Reveal();
        timer.Interval=850; timer.Tick+=(s,e)=>Scan(); timer.Start();
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Scan();
    }
    void ChangeLanguage(string preference)
    {
        Ui.Select(preference,System.Globalization.CultureInfo.CurrentUICulture);
        RefreshLabels();
        foreach(var card in cards) card.Invalidate();
        try { Ui.Save(); }
        catch(Exception err)
        {
            tray.ShowBalloonTip(3000,Name,Ui.T("Could not save language preference. ","无法保存语言偏好。")+err.Message,ToolTipIcon.Warning);
        }
    }
    void RefreshLabels()
    {
        show.Text=Ui.T("Show progress","显示进度");
        open.Text=Ui.T("Open latest log","打开最近的日志");
        auto.Text=Ui.T("Launch at sign-in","登录时启动");
        quit.Text=Ui.T("Quit","退出监控");
        language.Text=Ui.T("Language","语言");
        system.Text=Ui.T("Follow system","跟随系统");
        system.Checked=Ui.Preference=="auto";
        english.Checked=Ui.Preference=="en";
        chinese.Checked=Ui.Preference=="zh-CN";
        RefreshStatus();
    }
    void RefreshStatus()
    {
        status.Text=Ui.Activity(cards.Count(c=>c.Job.End==default(DateTime)));
        tray.Text="UE Build Monitor · "+status.Text;
    }
    void Reveal()
    {
        if(cards.Count==0) tray.ShowBalloonTip(2000,Name,Ui.T("Progress will appear automatically when a local UE build starts.","正在监听本机 UE 编译，检测到任务后会自动显示。"),ToolTipIcon.Info);
        foreach(var c in cards) c.Muted=false;
        Arrange();
    }
    void Scan()
    {
        if(Interlocked.Exchange(ref busy,1)!=0) return;
        var ui=SynchronizationContext.Current;
        ThreadPool.QueueUserWorkItem(_=>{
            try {
                var list=detector.Poll().ToArray();
                ui.Post(state=>{
                    foreach(var b in list)
                    {
                        if(b.Log!=null) lastLog=b.Log;
                        var existing=cards.FirstOrDefault(c=>c.Job.Id==b.Id && c.Job.Start==b.Start);
                        if(existing==null) cards.Add(new Card(b)); else existing.Job=b;
                    }
                    if(cards.Count>0) Arrange();
                    timer.Interval=cards.Count==0?850:500;
                    Interlocked.Exchange(ref busy,0);
                },null);
            } catch(Exception ex) { Debug.WriteLine(ex); Interlocked.Exchange(ref busy,0); }
        });
    }
    void Arrange()
    {
        var area=Screen.PrimaryScreen.WorkingArea;
        int y=area.Bottom-16;
        foreach(var c in cards.ToArray())
        {
            var b=c.Job;
            if(b.End!=default(DateTime) && (DateTime.Now-b.End).TotalSeconds>(b.Status==Result.Success?4:12))
            { cards.Remove(c); c.Dispose(); continue; }
            if(c.Muted) continue;
            y-=c.Height;
            c.Location=new Point(area.Right-16-c.Width,y); y-=8;
            if(!c.Visible) c.Show();
            c.Invalidate();
        }
        RefreshStatus();
    }
    protected override void ExitThreadCore()
    {
        timer.Dispose(); tray.Visible=false; tray.Icon.Dispose(); tray.Dispose();
        foreach(var c in cards) c.Dispose();
        if(Interlocked.Exchange(ref busy,1)==0) detector.Dispose();
        base.ExitThreadCore();
    }
    [STAThread] static void Main()
    {
        bool first;
        using(var gate=new Mutex(true,@"Local\UEBuildMonitor.Single",out first))
        {
            if(!first) return;
            SetProcessDPIAware(); Application.EnableVisualStyles();
            Application.Run(new MonitorApp());
            GC.KeepAlive(gate);
        }
    }
}
