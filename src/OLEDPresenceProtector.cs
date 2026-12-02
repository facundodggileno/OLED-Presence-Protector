using System;
using System.Text;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.IO;
using System.Management;

public static class TobiiOledProtector {
    [STAThread]
    public static int Main() {
        string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TobiiOLEDProtector");
        bool locked=false;
        using(var mutex=new System.Threading.Mutex(false,@"Local\TobiiOLEDProtector.v1")) {
            try {
                try { locked=mutex.WaitOne(0); }
                catch(System.Threading.AbandonedMutexException) { locked=true; }
                if(!locked) return 0;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Run(dir);
                return 0;
            } catch(Exception e) { Log(dir,"Fatal: "+e.ToString()); return 1; }
            finally { if(locked) mutex.ReleaseMutex(); }
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L,T,R,B; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int Size; public RECT Monitor,Work; public uint Flags; }
    delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb,IntPtr p);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder s,int n);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int n);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out RECT r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Auto)] static extern bool GetMonitorInfo(IntPtr h,ref MONITORINFO info);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int hgt,uint flags);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetLayeredWindowAttributes(IntPtr h,uint color,byte alpha,uint flags);

    sealed class Target { public IntPtr Hwnd; public uint Pid; public string Class; }
    static string ClassOf(IntPtr h) { var s=new StringBuilder(512); GetClassName(h,s,s.Capacity); return s.ToString(); }
    static bool FullMonitor(IntPtr h,out RECT r) {
        r=new RECT();
        if (!GetWindowRect(h,out r) || r.R-r.L<100 || r.B-r.T<100) return false;
        IntPtr mon=MonitorFromWindow(h,0);
        if (mon==IntPtr.Zero) return false;
        MONITORINFO m=new MONITORINFO(); m.Size=Marshal.SizeOf(typeof(MONITORINFO));
        if (!GetMonitorInfo(mon,ref m)) return false;
        return r.L==m.Monitor.L && r.T==m.Monitor.T && r.R==m.Monitor.R && r.B==m.Monitor.B;
    }
    static Target FindTarget(out string status) {
        var pids=new HashSet<uint>();
        foreach(var p in Process.GetProcessesByName("Tobii.EyeX.Interaction")) { using(p) { pids.Add((uint)p.Id); } }
        if(pids.Count==0) { status="Waiting for Tobii"; return null; }
        var found=new List<Target>();
        EnumWindows(delegate(IntPtr h,IntPtr unused) {
            uint pid; RECT r;
            if (GetWindowThreadProcessId(h,out pid)==0 || !pids.Contains(pid)) return true;
            if ((GetWindowLong(h,-20)&0x80000)==0) return true;
            string c=ClassOf(h);
            if (!c.StartsWith("HwndWrapper[Tobii.EyeX.Interaction.exe;",StringComparison.Ordinal) || !FullMonitor(h,out r)) return true;
            found.Add(new Target {Hwnd=h,Pid=pid,Class=c});
            return true;
        },IntPtr.Zero);
        if(found.Count!=1) { status=found.Count==0?"Waiting for Tobii overlay":"Ambiguous Tobii windows - waiting"; return null; }
        status="Ready"; return found[0];
    }
    static bool Valid(Target t,out RECT r) {
        r=new RECT(); uint pid;
        return t!=null && IsWindow(t.Hwnd) && GetWindowThreadProcessId(t.Hwnd,out pid)!=0 && pid==t.Pid && ClassOf(t.Hwnd)==t.Class && (GetWindowLong(t.Hwnd,-20)&0x80000)!=0 && FullMonitor(t.Hwnd,out r);
    }
    sealed class BlackWindow : Form {
        public BlackWindow() {
            Text="OLED Presence Protector"; BackColor=Color.Black; FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual; ShowInTaskbar=false; TopMost=true; AutoScaleMode=AutoScaleMode.None;
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var p=base.CreateParams; p.ExStyle|=0x08000000|0x00000080|0x00080000|0x00000020; return p; } }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if(!SetLayeredWindowAttributes(Handle,0,255,2)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()); }
    }
    static void Log(string dir,string message) {
        try {
            Directory.CreateDirectory(dir); string path=Path.Combine(dir,"status.log");
            if(File.Exists(path) && new FileInfo(path).Length>262144) File.WriteAllText(path,"");
            File.AppendAllText(path,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" "+message+Environment.NewLine);
        } catch { }
    }
    sealed class PanelBrightness {
        public string Instance;
        public int Current, Minimum;
    }
    static PanelBrightness ReadPanel() {
        var candidates=new List<PanelBrightness>();
        var internalNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Match the actual internal connector, not Windows display numbering.
        try {
            using(var query=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorConnectionParams WHERE Active=TRUE"))
            using(var rows=query.Get()) {
                foreach(ManagementObject row in rows) using(row) {
                    uint tech=Convert.ToUInt32(row["VideoOutputTechnology"]);
                    if(tech==6 || tech==11 || tech==13 || tech==0x80000000u)
                        internalNames.Add(Convert.ToString(row["InstanceName"]));
                }
            }
        } catch(ManagementException) { /* Known BOE panel can still be identified. */ }
        using(var query=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorBrightness WHERE Active=TRUE"))
        using(var rows=query.Get()) {
            foreach(ManagementObject row in rows) using(row) {
                string name=Convert.ToString(row["InstanceName"]);
                if(!name.StartsWith(@"DISPLAY\BOE0B8B\",StringComparison.OrdinalIgnoreCase) && !internalNames.Contains(name)) continue;
                int current=Convert.ToInt32(row["CurrentBrightness"]), min=100;
                byte[] levels=row["Level"] as byte[];
                if(levels!=null && levels.Length>0) { foreach(byte b in levels) if(b<min) min=b; }
                else min=0;
                candidates.Add(new PanelBrightness {Instance=name,Current=current,Minimum=min});
            }
        }
        // Prefer the confirmed Lenovo BOE panel if more than one candidate exists.
        var known=candidates.FindAll(delegate(PanelBrightness p) { return p.Instance.StartsWith(@"DISPLAY\BOE0B8B\",StringComparison.OrdinalIgnoreCase); });
        if(known.Count==1) return known[0];
        if(candidates.Count==1) return candidates[0];
        throw new InvalidOperationException(candidates.Count==0 ? "Panel interno no disponible mediante WMI." : "Hay varios paneles internos; no se cambiara el brillo.");
    }
    static void WritePanel(PanelBrightness panel, byte value, string dir) {
        using(var query=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
        using(var rows=query.Get()) {
            foreach(ManagementObject row in rows) using(row) {
                if(!String.Equals(Convert.ToString(row["InstanceName"]),panel.Instance,StringComparison.OrdinalIgnoreCase)) continue;
                using(var args=row.GetMethodParameters("WmiSetBrightness")) {
                    args["Timeout"]=(uint)0; args["Brightness"]=value;
                    using(var result=row.InvokeMethod("WmiSetBrightness",args,null)) {
                        // Some drivers apply brightness even when WMI reports a nonzero status.
                        // Keep the status for diagnostics; refresh the actual panel brightness afterward.
                        if(result==null) Log(dir,"Brightness WMI: no return object");
                        else if(result["ReturnValue"]==null) Log(dir,"Brightness WMI: no return value");
                        else if(Convert.ToUInt32(result["ReturnValue"])!=0) Log(dir,"Brightness WMI status: "+result["ReturnValue"]);
                    }
                }
                return;
            }
        }
        throw new InvalidOperationException("No se encontro el control de brillo del panel interno.");
    }
    static bool LoadPaused(string dir) {
        try { return File.ReadAllText(Path.Combine(dir,"protector-state.txt")).Trim()=="disabled"; }
        catch { return false; }
    }
    static void SavePaused(string dir,bool paused) {
        try { File.WriteAllText(Path.Combine(dir,"protector-state.txt"),paused?"disabled":"enabled"); }
        catch(Exception e) { Log(dir,"Save state: "+e.Message); }
    }
    static Icon LoadAppIcon(string dir) {
        try {
            string iconPath=Path.Combine(dir,"TobiiOLED-Icon.ico");
            if(File.Exists(iconPath)) return new Icon(iconPath);
        } catch { }
        return SystemIcons.Application;
    }
    public static void Run(string dir) {
        IntPtr previousDpi=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            using(var context=new ApplicationContext())
            using(var form=new BlackWindow())
            using(var appIcon=LoadAppIcon(dir))
            using(var timer=new Timer())
            using(var tray=new NotifyIcon())
            using(var menu=new ContextMenuStrip()) {
                bool paused=LoadPaused(dir), hotkeyDown=false, menuOpen=false;
                try { form.Icon=appIcon; } catch { }
                Target target=null;
                string status="Starting", lastStatus="";
                long nextScan=0;
                var clock=Stopwatch.StartNew();
                var info=new ToolStripMenuItem("Iniciando"); info.Enabled=false; menu.Items.Add(info);
                var pause=new ToolStripMenuItem(); menu.Items.Add(pause);
                var brightness=new ToolStripMenuItem("Brillo laptop: consultar"); menu.Items.Add(brightness);
                menu.Items.Add(new ToolStripSeparator());
                var exit=new ToolStripMenuItem("Salir hasta el proximo inicio de sesion"); menu.Items.Add(exit);
                Action updatePause=delegate {
                    pause.Text=paused?"Protector: Deshabilitado (habilitar)":"Protector: Habilitado (deshabilitar)";
                    pause.Checked=!paused;
                };
                updatePause();
                Action toggle=delegate { paused=!paused; SavePaused(dir,paused); updatePause(); if(paused) form.Hide(); nextScan=0; };
                int lastZeroRead=-1;
                string lastZeroPanel=null;
                Func<PanelBrightness,bool> atMinimum=delegate(PanelBrightness p) {
                    return p.Current<=Math.Max(1,p.Minimum) || (p.Instance==lastZeroPanel && p.Current==lastZeroRead);
                };
                Action refreshBrightness=delegate {
                    try {
                        PanelBrightness p=ReadPanel();
                        if(lastZeroPanel!=p.Instance || lastZeroRead!=p.Current) { lastZeroPanel=null; lastZeroRead=-1; }
                        brightness.Text="Brillo laptop: "+p.Current+"% (poner "+(atMinimum(p)?"100%":"0%")+")";
                        brightness.Enabled=true;
                        brightness.ToolTipText="Cambia solo el brillo del panel integrado, no el OLED externo.";
                    } catch(Exception e) {
                        brightness.Text="Brillo laptop: no disponible"; brightness.Enabled=false; brightness.ToolTipText=e.Message;
                    }
                };
                pause.Click+=delegate { toggle(); };
                brightness.Click+=delegate {
                    try {
                        PanelBrightness p=ReadPanel();
                        byte requested=(byte)(atMinimum(p)?100:0);
                        WritePanel(p,requested,dir);
                        lastZeroPanel=null; lastZeroRead=-1;
                        if(requested==0) {
                            PanelBrightness result=ReadPanel();
                            if(result.Instance==p.Instance && result.Current!=p.Current) { lastZeroPanel=result.Instance; lastZeroRead=result.Current; }
                        }
                        Log(dir,"Laptop brightness requested: "+requested+"%");
                    } catch(Exception e) {
                        Log(dir,"Brightness: "+e.Message);
                    }
                    refreshBrightness();
                };
                menu.ShowItemToolTips=true;
                menu.Opening+=delegate { menuOpen=true; form.Hide(); updatePause(); refreshBrightness(); };
                menu.Closed+=delegate { menuOpen=false; };
                exit.Click+=delegate { timer.Stop(); form.Hide(); tray.Visible=false; context.ExitThread(); };
                tray.Icon=appIcon; tray.Text="OLED Presence Protector"; tray.ContextMenuStrip=menu; tray.Visible=true;
                tray.DoubleClick+=delegate { toggle(); };
                timer.Interval=150;
                timer.Tick+=delegate {
                    try {
                        bool chord=(GetAsyncKeyState(0x11)&0x8000)!=0 && (GetAsyncKeyState(0x12)&0x8000)!=0 && (GetAsyncKeyState(0x7B)&0x8000)!=0;
                        if(chord && !hotkeyDown) toggle(); hotkeyDown=chord;
                        if(paused) { form.Hide(); status="Deshabilitado"; }
                        else if(menuOpen) { form.Hide(); status="Menu abierto"; }
                        else {
                            if(clock.ElapsedMilliseconds>=nextScan) {
                                target=FindTarget(out status); nextScan=clock.ElapsedMilliseconds+1000;
                            }
                            RECT r;
                            if(!Valid(target,out r)) {
                                form.Hide(); target=null;
                                if(status=="Ready" || status=="Black overlay" || status=="Present") status="Waiting for Tobii overlay";
                            } else if(!IsWindowVisible(target.Hwnd)) { form.Hide(); status="Present"; }
                            else {
                                if(!form.Visible) { form.Bounds=Rectangle.FromLTRB(r.L,r.T,r.R,r.B); form.Show(); }
                                if(!SetWindowPos(form.Handle,new IntPtr(-1),r.L,r.T,r.R-r.L,r.B-r.T,0x0010|0x0040)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                                status="Black overlay";
                            }
                        }
                    } catch(Exception e) { form.Hide(); target=null; nextScan=clock.ElapsedMilliseconds+3000; status="Error - retrying"; if(lastStatus!=status) Log(dir,e.Message); }
                    if(status!=lastStatus) { info.Text=status=="Present"?"Presencia detectada":status=="Black overlay"?"OLED protegido":status=="Waiting for Tobii"?"Esperando a Tobii":status=="Waiting for Tobii overlay"?"Esperando overlay de Tobii":status; tray.Text="OLED Presence Protector - "+status; Log(dir,status); lastStatus=status; }
                };
                Log(dir,"Started"); timer.Start();
                try { Application.Run(context); }
                finally { timer.Stop(); form.Hide(); tray.Visible=false; Log(dir,"Stopped"); }
            }
        } finally { if(previousDpi!=IntPtr.Zero) SetThreadDpiAwarenessContext(previousDpi); }
    }
}
