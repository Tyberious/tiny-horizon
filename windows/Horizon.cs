using System;
using System.Drawing;
using System.IO;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Threading;
using System.Net;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Globalization;
using System.Windows.Forms;
using Microsoft.Win32;

internal class Horizon {
    [StructLayout(LayoutKind.Sequential)] struct Memory {
        public uint length, load;
        public ulong total, available, page, pageAvailable, virtualSize, virtualAvailable, extended;
    }
    [StructLayout(LayoutKind.Sequential)] struct Vram {public ulong total, free, used;}
    [StructLayout(LayoutKind.Sequential)] struct Load {public uint gpu, memory;}
    [DllImport("kernel32")] static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Memory m);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    static Icon TrayIcon() {
        using(Bitmap b=new Bitmap(32,32))
        using(Graphics g=Graphics.FromImage(b)) {
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillEllipse(Brushes.MidnightBlue,0,0,31,31);
            g.FillEllipse(Brushes.PeachPuff,11,5,13,13);
            g.FillPolygon(Brushes.Turquoise,new Point[]{new Point(2,21),new Point(12,11),
                new Point(19,19),new Point(24,14),new Point(30,21)});
            g.FillRectangle(Brushes.White,8,24,16,2);
            IntPtr h=b.GetHicon();
            try { return (Icon)Icon.FromHandle(h).Clone(); }
            finally { DestroyIcon(h); }
        }
    }
    [DllImport("nvml.dll")] static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] static extern int nvmlShutdown();
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out IntPtr device);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr device,out Load u);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr device,out Vram m);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr device,uint sensor,out uint t);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr device,out uint mw);
    static ulong lastIdle,lastTotal;
    static IntPtr gpu;
    static bool nvml;
    static uint sequence;
    static string deviceId, location;
    static volatile string status="Looking for the display";
    static readonly ManualResetEvent quit = new ManualResetEvent(false);
    static readonly string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ESP32LCD");
    static readonly string statusFile=Path.Combine(folder,"status.txt");

    static string Sample() {
        ulong idle,kernel,user;
        int cpu=-1,ram=-1,load=-1,temperature=-1,power=-1,video=-1;
        if(GetSystemTimes(out idle,out kernel,out user)) {
            ulong total=kernel+user;
            if(lastTotal!=0 && total>lastTotal)
                cpu=(int)Math.Max(0,Math.Round(100-100.0*(idle-lastIdle)/(total-lastTotal)));
            lastTotal=total;lastIdle=idle;
        }
        Memory mem=new Memory();
        mem.length=(uint)Marshal.SizeOf(mem);
        if(GlobalMemoryStatusEx(ref mem)) ram=(int)mem.load;
        try {
            if(!nvml) nvml=nvmlInit_v2()==0;
            if(nvml && gpu==IntPtr.Zero) nvmlDeviceGetHandleByIndex_v2(0,out gpu);
            if(gpu!=IntPtr.Zero) {
                Load l; Vram m; uint n;
                if(nvmlDeviceGetUtilizationRates(gpu,out l)==0) load=(int)l.gpu;
                if(nvmlDeviceGetTemperature(gpu,0,out n)==0) temperature=(int)n;
                if(nvmlDeviceGetPowerUsage(gpu,out n)==0) power=(int)Math.Round(n/1000.0);
                if(nvmlDeviceGetMemoryInfo(gpu,out m)==0) video=(int)Math.Round(m.used/107374182.4);
                if(load<0 && temperature<0 && video<0) gpu=IntPtr.Zero;
            }
        } catch(DllNotFoundException) {} catch(EntryPointNotFoundException) {}
        long local=(DateTime.Now.Ticks-new DateTime(1970,1,1).Ticks)/TimeSpan.TicksPerSecond;
        string payload=String.Format(System.Globalization.CultureInfo.InvariantCulture,
            "HZ1 {0} {1} {2} {3} {4} {5} {6} {7}",++sequence,local,cpu,ram,load,temperature,power,video);
        return Checksum(payload);
    }
    static string Checksum(string payload) {
        ushort crc=65535;
        foreach(char ch in payload) {
            crc^=(ushort)(ch<<8);
            for(int i=0;i<8;i++) crc=(ushort)((crc&32768)!=0?(crc<<1)^4129:crc<<1);
        }
        return payload+"*"+crc.ToString("X4");
    }
    static readonly object weatherLock=new object();
    static string forecast;
    static DateTime received;
    static int Number(object v) {
        if(v==null) throw new InvalidDataException();
        return Convert.ToInt32(v,CultureInfo.InvariantCulture);
    }
    static string Fetch() {
        string url="https://api.open-meteo.com/v1/forecast?"+location+
            "&current=temperature_2m,weather_code,is_day&daily=weather_code,temperature_2m_max,temperature_2m_min"+
            "&temperature_unit=fahrenheit&timezone=auto&forecast_days=4";
        var req=(HttpWebRequest)WebRequest.Create(url);
        req.Timeout=10000;req.ReadWriteTimeout=10000;req.UserAgent="Tiny-Horizon-Link/1.0";
        req.AllowAutoRedirect=false;
        using(var response=req.GetResponse())
        using(var reader=new StreamReader(response.GetResponseStream())) {
            var json=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(reader.ReadToEnd());
            var current=(Dictionary<string,object>)json["current"];
            var daily=(Dictionary<string,object>)json["daily"];
            var codes=(System.Collections.IList)daily["weather_code"];
            var high=(System.Collections.IList)daily["temperature_2m_max"];
            var low=(System.Collections.IList)daily["temperature_2m_min"];
            var date=DateTime.Parse((string)current["time"],CultureInfo.InvariantCulture);
            string message="WX1 "+Number(current["temperature_2m"])+" "+Number(current["weather_code"])+
                " "+Number(current["is_day"])+" "+(int)date.DayOfWeek;
            for(int i=0;i<4;i++) {
                if(i>0) message+=" "+Number(codes[i]);
                message+=" "+Number(high[i])+" "+Number(low[i]);
            }
            return Checksum(message);
        }
    }
    static void ForecastWorker() {
        while(!quit.WaitOne(0)) {
            int minutes=15;
            try {
                string data=Fetch();
                lock(weatherLock) {forecast=data;received=DateTime.UtcNow;}
            } catch(Exception) {minutes=2;}
            quit.WaitOne(TimeSpan.FromMinutes(minutes));
        }
    }

    // Match the configured USB serial number to its Windows composite device.
    static string Port() {
        const string root=@"SYSTEM\CurrentControlSet\Enum\USB\VID_303A&PID_1001";
        using(RegistryKey board=Registry.LocalMachine.OpenSubKey(root+@"\"+deviceId))
        using(RegistryKey ports=Registry.LocalMachine.OpenSubKey(root+"&MI_00")) {
            if(board==null || ports==null) return null;
            string id=board.GetValue("ContainerID") as string;
            if(String.IsNullOrEmpty(id)) return null;
            foreach(string sub in ports.GetSubKeyNames())
            using(RegistryKey entry=ports.OpenSubKey(sub)) {
                if(entry==null || id!=(string)entry.GetValue("ContainerID")) continue;
                using(RegistryKey settings=entry.OpenSubKey("Device Parameters")) {
                    if(settings==null) continue;
                    string name=settings.GetValue("PortName") as string;
                    if(Array.IndexOf(SerialPort.GetPortNames(),name)>=0) return name;
                }
            }
        }
        return null;
    }

    static string Exchange(SerialPort p,string request,string prefix) {
        p.WriteLine(request);
        var timer=System.Diagnostics.Stopwatch.StartNew();
        while(timer.ElapsedMilliseconds<2000) {
            string s=p.ReadLine().Trim();
            if(s.StartsWith(prefix,StringComparison.Ordinal)) return s;
        }
        throw new TimeoutException();
    }
    static void Report(string s) {
        if(status==s) return;
        status=s;
        try { File.WriteAllText(statusFile,DateTime.Now.ToString("s")+" "+s); } catch(IOException) {}
    }
    static void Stream() {
        while(!quit.WaitOne(0)) {
            try {
                string port=Port();
                if(port==null) Report("Display disconnected");
                else using(SerialPort p=new SerialPort(port,115200)) {
                    p.ReadTimeout=1800;p.WriteTimeout=800;p.DtrEnable=false;p.RtsEnable=false;
                    p.Open();
                    Exchange(p,"HORIZON?","HORIZON/1 ");
                    string[] pages={"Clock","System","Graphics","Weather"};
                    DateTime sent=DateTime.MinValue;
                    while(!quit.WaitOne(0)) {
                        var started=System.Diagnostics.Stopwatch.StartNew();
                        string packet=Sample();
                        string ack=Exchange(p,packet,"OK "+sequence+" ");
                        int page=Int32.Parse(ack.Split(' ')[2]);
                        string weather; DateTime stamp;
                        lock(weatherLock) {weather=forecast;stamp=received;}
                        if(weather!=null && stamp!=sent && DateTime.UtcNow-stamp<TimeSpan.FromMinutes(16)) {
                            string confirmation=Exchange(p,weather,"WXOK ");
                            sent=stamp;
                            File.WriteAllText(Path.Combine(folder,"weather.txt"),DateTime.Now.ToString("s")+" "+confirmation);
                        }
                        Report("Live on "+port+" | "+pages[page]);
                        quit.WaitOne(Math.Max(0,1000-(int)started.ElapsedMilliseconds));
                    }
                }
            } catch(Exception ex) {Report("Retrying | "+ex.GetType().Name);}
            quit.WaitOne(2500);
        }
    }

    [STAThread] static int Main(string[] args) {
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        Directory.CreateDirectory(folder);
        var deviceFile=Path.Combine(folder,"device.txt");
        if(!File.Exists(deviceFile)) {
            MessageBox.Show("Run windows\\Install.ps1 to pair your display.","Tiny Horizon Link");
            return 1;
        }
        deviceId=File.ReadAllText(deviceFile).Trim();
        var settings=Path.Combine(folder,"location.txt");
        if(File.Exists(settings)) {
            var coordinates=File.ReadAllLines(settings);
            double lat,lon;
            if(coordinates.Length==2 &&
                Double.TryParse(coordinates[0],NumberStyles.Float,CultureInfo.InvariantCulture,out lat) &&
                Double.TryParse(coordinates[1],NumberStyles.Float,CultureInfo.InvariantCulture,out lon) &&
                Math.Abs(lat)<=90 && Math.Abs(lon)<=180) {
                location=String.Format(CultureInfo.InvariantCulture,"latitude={0}&longitude={1}",lat,lon);
            }
        }
        if(args.Length>0 && args[0]=="--test") {
            Sample();Thread.Sleep(1050);
            string packet=Sample();
            Console.WriteLine(Port()+" "+packet);
            Console.WriteLine(location==null?"Weather disabled":Fetch());
            if(nvml) nvmlShutdown();
            return 0;
        }
        bool first;
        using(Mutex mutex=new Mutex(true,@"Local\HorizonESP32LCD",out first)) {
            if(!first) return 0;
            Application.EnableVisualStyles();
            using(Icon icon=TrayIcon())
            using(NotifyIcon tray=new NotifyIcon())
            using(ContextMenuStrip menu=new ContextMenuStrip())
            using(var refresh=new System.Windows.Forms.Timer()) {
                var title=menu.Items.Add("Tiny Horizon Link");title.Enabled=false;
                menu.Items.Add("Weather by Open-Meteo",null,delegate {
                    System.Diagnostics.Process.Start("https://open-meteo.com/");
                });
                menu.Items.Add("Exit",null,delegate { Application.Exit(); });
                tray.Icon=icon;tray.ContextMenuStrip=menu;
                tray.Text="Tiny Horizon Link";tray.Visible=true;
                refresh.Interval=500;
                refresh.Tick+=delegate {
                    title.Text=status;
                    string tip="Tiny Horizon Link | "+status;
                    tray.Text=tip.Substring(0,Math.Min(63,tip.Length));
                };
                refresh.Start();
                var worker=new Thread(Stream);worker.IsBackground=true;worker.Start();
                if(location!=null) {
                    var weatherWorker=new Thread(ForecastWorker);weatherWorker.IsBackground=true;weatherWorker.Start();
                }
                Application.Run();
                tray.Visible=false;
                quit.Set();
                if(worker.Join(3000) && nvml) nvmlShutdown();
            }
        }
        return 0;
    }
}
