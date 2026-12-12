using System;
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
    internal static volatile LinkSettings Active;
    internal static volatile string Status="Looking for the display";
    internal static volatile string WeatherStatus="Weather off";
    static readonly AutoResetEvent weatherChanged=new AutoResetEvent(false);
    static readonly AutoResetEvent deviceChanged=new AutoResetEvent(false);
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
    internal static string Checksum(string payload) {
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
    internal static string Fetch(string location) {
        string url="https://api.open-meteo.com/v1/forecast?"+location+
            "&current=temperature_2m,weather_code,is_day&daily=weather_code,temperature_2m_max,temperature_2m_min"+
            "&temperature_unit=fahrenheit&timezone=auto&forecast_days=4";
        var json=Request(url);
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
    static Dictionary<string,object> Request(string url) {
        var req=(HttpWebRequest)WebRequest.Create(url);
        req.Timeout=10000;
        req.ReadWriteTimeout=10000;
        req.UserAgent="Tiny-Horizon-Link/1.1";
        req.AllowAutoRedirect=false;
        using(var response=req.GetResponse())
        using(var reader=new StreamReader(response.GetResponseStream()))
            return new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(reader.ReadToEnd());
    }

    internal sealed class PlaceResult {
        public string Name, Latitude, Longitude;
        public override string ToString() { return Name; }
    }
    internal static List<PlaceResult> Search(string query) {
        string url="https://geocoding-api.open-meteo.com/v1/search?count=10&language=en&name="+Uri.EscapeDataString(query);
        var json=Request(url);
        var results=new List<PlaceResult>();
        if(!json.ContainsKey("results")) return results;
        foreach(Dictionary<string,object> item in (System.Collections.IList)json["results"]) {
            string lat=Convert.ToString(item["latitude"],CultureInfo.InvariantCulture);
            string lon=Convert.ToString(item["longitude"],CultureInfo.InvariantCulture);
            if(!LinkSettings.ValidCoordinates(lat,lon)) continue;
            var parts=new List<string>();
            foreach(string key in new[]{"name","admin1","country_code"}) {
                if(item.ContainsKey(key) && !parts.Contains((string)item[key])) parts.Add((string)item[key]);
            }
            results.Add(new PlaceResult {Name=String.Join(", ",parts),Latitude=lat,Longitude=lon});
        }
        return results;
    }

    static void ForecastWorker() {
        WaitHandle[] signals={quit,weatherChanged};
        while(!quit.WaitOne(0)) {
            string query=Active.LocationQuery;
            int wait=Timeout.Infinite;
            if(query!=null) {
                try {
                    string data=Fetch(query);
                    lock(weatherLock) {
                        if(query==Active.LocationQuery) {
                            forecast=data;
                            received=DateTime.UtcNow;
                            WeatherStatus="Updated "+received.ToLocalTime().ToShortTimeString();
                        }
                    }
                    wait=15*60000;
                } catch(Exception) {
                    lock(weatherLock) {
                        if(query==Active.LocationQuery) WeatherStatus="Offline. Retrying in 2 minutes";
                    }
                    wait=2*60000;
                }
            }
            WaitHandle.WaitAny(signals,wait);
        }
    }

    // Only enumerate native ESP32 USB serial devices. Never probe unrelated COM ports.
    internal static Dictionary<string,string> Displays() {
        var connected=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        const string root=@"SYSTEM\CurrentControlSet\Enum\USB\VID_303A&PID_1001";
        using(RegistryKey boards=Registry.LocalMachine.OpenSubKey(root))
        using(RegistryKey ports=Registry.LocalMachine.OpenSubKey(root+"&MI_00")) {
            if(boards==null || ports==null) return connected;
            string[] names=SerialPort.GetPortNames();
            var containers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(string sub in ports.GetSubKeyNames())
            using(RegistryKey entry=ports.OpenSubKey(sub)) {
                if(entry==null) continue;
                string id=entry.GetValue("ContainerID") as string;
                using(RegistryKey settings=entry.OpenSubKey("Device Parameters")) {
                    if(settings==null || String.IsNullOrEmpty(id)) continue;
                    string name=settings.GetValue("PortName") as string;
                    if(Array.IndexOf(names,name)>=0) containers[id]=name;
                }
            }
            foreach(string sub in boards.GetSubKeyNames())
            using(RegistryKey board=boards.OpenSubKey(sub)) {
                string serial=LinkSettings.NormalizeSerial(sub);
                if(board==null || serial==null) continue;
                string id=board.GetValue("ContainerID") as string;
                if(!String.IsNullOrEmpty(id) && containers.ContainsKey(id)) connected[serial]=containers[id];
            }
        }
        return connected;
    }

    static string Port(string serial) {
        string port;
        return serial!=null && Displays().TryGetValue(serial,out port)?port:null;
    }

    static string Exchange(SerialPort p,string request,string prefix) {
        p.WriteLine(request);
        var timer=System.Diagnostics.Stopwatch.StartNew();
        while(timer.ElapsedMilliseconds<p.ReadTimeout) {
            string s=p.ReadLine().Trim();
            if(s.StartsWith(prefix,StringComparison.Ordinal)) return s;
        }
        throw new TimeoutException();
    }

    // A delayed USB reply should cost one sample, not the whole connection.
    // Never repeat an old poll. Its command may already have been consumed.
    internal sealed class UsbStream {
        readonly Func<string,string,string> send;
        readonly Action<string> missed;
        int failures;
        internal UsbStream(Func<string,string,string> exchange,Action<string> onMiss) {
            send=exchange;missed=onMiss;
        }
        internal string Request(string request,string prefix) {
            try {
                string reply=send(request,prefix);
                failures=0;
                return reply;
            } catch(TimeoutException) {
                missed(request.Substring(0,3));
                if(++failures>=3) throw;
                return null;
            }
        }
    }

    // Keep just the latest connection event and counters, never packet contents.
    static int missedReplies,reconnects;
    internal static void WriteDiagnostic(string path,string message) {
        // A locked or read-only status file must not take down the serial worker.
        try {File.WriteAllText(path,DateTime.Now.ToString("s")+" "+message);}
        catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
    static void LinkHealth(string reason) {
        WriteDiagnostic(Path.Combine(folder,"link-health.txt"),
            reason+" missed="+missedReplies+" reconnects="+reconnects);
    }
    static void Report(string s) {
        if(Status==s) return;
        Status=s;
        WriteDiagnostic(statusFile,s);
    }

    static void Stream() {
        WaitHandle[] signals={quit,deviceChanged};
        MediaLink media=null;
        int retries=0;
        LinkHealth("Started");
        while(!quit.WaitOne(0)) {
            int retryDelay=2500;
            try {
                string serial=Active.SerialNumber;
                string port=Port(serial);
                if(port==null) Report(serial==null?"Select a display":"Display disconnected");
                else using(SerialPort p=new SerialPort(port,115200)) {
                    p.ReadTimeout=1800;p.WriteTimeout=800;p.DtrEnable=false;p.RtsEnable=false;
                    p.Open();
                    string hello=Exchange(p,"HORIZON?","HORIZON/1 ");
                    bool supportsMedia=Array.IndexOf(hello.Split(' '),"media=1")>=0;
                    p.ReadTimeout=300;
                    p.WriteTimeout=350;
                    var usb=new UsbStream((request,prefix)=>Exchange(p,request,prefix),
                        kind=>{++missedReplies;LinkHealth("Timeout "+kind);});
                    Func<string,string,string> exchange=usb.Request;
                    string[] pages={"Clock","System","Graphics","Weather"};
                    DateTime sent=DateTime.MinValue;
                    bool playingPage=false;
                    while(!quit.WaitOne(0) && serial==Active.SerialNumber) {
                        var started=System.Diagnostics.Stopwatch.StartNew();
                        string packet=Sample();
                        string ack=exchange(packet,"OK "+sequence+" ");
                        if(ack!=null) {
                            int page=Int32.Parse(ack.Split(' ')[2],CultureInfo.InvariantCulture);
                            playingPage=supportsMedia && ack.EndsWith(" MEDIA",StringComparison.Ordinal);
                            string name=playingPage?"Now Playing":page>=0 && page<pages.Length?pages[page]:"Display";
                            Report("Live on "+port+" | "+name);
                            retries=0;
                        }
                        string weather; DateTime stamp;
                        lock(weatherLock) {weather=forecast;stamp=received;}
                        if(weather!=null && stamp!=sent && DateTime.UtcNow-stamp<TimeSpan.FromMinutes(16)) {
                            string confirmation=exchange(weather,"WXOK ");
                            if(confirmation!=null) {
                                sent=stamp;
                                WriteDiagnostic(Path.Combine(folder,"weather.txt"),confirmation);
                            }
                        }
                        // Keep stats at 1 Hz while giving the touch controls a shorter round trip.
                        do {
                            if(playingPage) {
                                if(media==null) media=new MediaLink(new WindowsMedia(),quit);
                                media.Poll(exchange);
                            }
                            int remaining=1000-(int)started.ElapsedMilliseconds;
                            if(remaining<=0 || WaitHandle.WaitAny(signals,playingPage?Math.Min(125,remaining):remaining)
                                !=WaitHandle.WaitTimeout) break;
                        } while(playingPage && started.ElapsedMilliseconds<1000);
                    }
                    continue;
                }
            } catch(Exception ex) {
                ++reconnects;
                LinkHealth("Reopen "+ex.GetType().Name);
                Report("Retrying | "+ex.GetType().Name);
                if(++retries<=2) retryDelay=250;
            }
            WaitHandle.WaitAny(signals,retryDelay);
        }
    }

    static readonly string shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"Horizon ESP32LCD.lnk");
    internal static bool StartAtLogin { get {return File.Exists(shortcut);} }

    static void SetStartup(bool enable) {
        if(enable==StartAtLogin) return;
        if(!enable) {File.Delete(shortcut);return;}
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link=shell.CreateShortcut(shortcut);
        try {
            link.TargetPath=Application.ExecutablePath;
            link.WorkingDirectory=folder;
            link.Description="Tiny Horizon Link";
            link.Save();
        } finally {
            Marshal.FinalReleaseComObject(link);
            Marshal.FinalReleaseComObject(shell);
        }
    }

    internal static void Apply(LinkSettings next,bool startup) {
        bool wasEnabled=StartAtLogin;
        SetStartup(startup);
        try {next.Save(folder);}
        catch {SetStartup(wasEnabled);throw;}
        LinkSettings previous=Active;
        lock(weatherLock) {
            Active=next;
            if(previous.LocationQuery!=next.LocationQuery) {
                forecast=null;
                WeatherStatus=next.WeatherEnabled?"Updating forecast...":"Weather off";
                weatherChanged.Set();
            }
        }
        if(previous.SerialNumber!=next.SerialNumber) deviceChanged.Set();
    }

    static SettingsForm window;
    static void OpenSettings() {
        if(window==null || window.IsDisposed) {
            window=new SettingsForm(Apply);
            window.Show();
        }
        if(window.WindowState==FormWindowState.Minimized) window.WindowState=FormWindowState.Normal;
        window.Activate();
    }

    static void Configure(string[] args) {
        int serial=Array.IndexOf(args,"--serial");
        int weather=Array.IndexOf(args,"--weather");
        if(serial>=0) {
            Active.SerialNumber=LinkSettings.NormalizeSerial(args[serial+1]);
            if(Active.SerialNumber==null) throw new ArgumentException("Invalid display serial number.");
        }
        if(weather>=0) {
            Active.Latitude=args[weather+1]; Active.Longitude=args[weather+2];
            Active.Place="";
            Active.WeatherEnabled=true;
            if(Active.LocationQuery==null) throw new ArgumentException("Invalid weather coordinates.");
        }
        if(Active.SerialNumber!=null && (serial>=0 || weather>=0 ||
            !File.Exists(Path.Combine(folder,"settings.json")))) Active.Save(folder);
        if(Array.IndexOf(args,"--startup")>=0) SetStartup(true);
    }

    static int Run(string[] args) {
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        Directory.CreateDirectory(folder);
        Active=LinkSettings.Load(folder);
        if(args.Length>0 && args[0]=="--test") {
            Sample();Thread.Sleep(1050);
            Console.WriteLine(Port(Active.SerialNumber)+" "+Sample());
            Console.WriteLine(Active.LocationQuery==null?"Weather disabled":Fetch(Active.LocationQuery));
            if(nvml) nvmlShutdown();
            return 0;
        }
        bool first;
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\TinyHorizonSettings",out first)) {
            if(!first) {show.Set();return 0;}
            using(var mutex=new Mutex(true,@"Local\HorizonESP32LCD",out first)) {
                if(!first) throw new InvalidOperationException("Exit the previous version of Link from the tray first.");
                Configure(args);
                if(Active.LocationQuery!=null) WeatherStatus="Updating forecast...";
                using(var icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                using(NotifyIcon tray=new NotifyIcon())
                using(ContextMenuStrip menu=new ContextMenuStrip())
                using(var refresh=new System.Windows.Forms.Timer()) {
                    var title=menu.Items.Add("Tiny Horizon Link");title.Enabled=false;
                    menu.Items.Add("Settings...",null,delegate { OpenSettings(); });
                    menu.Items.Add("Weather by Open-Meteo",null,delegate {
                        System.Diagnostics.Process.Start("https://open-meteo.com/");
                    });
                    menu.Items.Add("Exit",null,delegate { Application.Exit(); });
                    tray.Icon=icon;tray.ContextMenuStrip=menu;
                    tray.DoubleClick+=delegate { OpenSettings(); };
                    tray.Text="Tiny Horizon Link";tray.Visible=true;
                    refresh.Interval=500;
                    refresh.Tick+=delegate {
                        if(show.WaitOne(0)) OpenSettings();
                        title.Text=Status;
                        string tip="Tiny Horizon Link | "+Status;
                        tray.Text=tip.Substring(0,Math.Min(63,tip.Length));
                        if(window!=null && !window.IsDisposed) window.UpdateStatus();
                    };
                    refresh.Start();
                    var worker=new Thread(Stream);worker.IsBackground=true;worker.Start();
                    var weatherWorker=new Thread(ForecastWorker);weatherWorker.IsBackground=true;weatherWorker.Start();
                    if(Active.SerialNumber==null || Array.IndexOf(args,"--settings")>=0) OpenSettings();
                    Application.Run();
                    tray.Visible=false;
                    quit.Set();
                    if(worker.Join(3000) && nvml) nvmlShutdown();
                }
            }
        }
        return 0;
    }

    [STAThread] static int Main(string[] args) {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try {return Run(args);}
        catch(Exception ex) {
            MessageBox.Show(ex.Message,"Tiny Horizon Link",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 1;
        }
    }
}
