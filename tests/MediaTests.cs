using System;
using System.Collections.Generic;
using System.Threading;

internal static class MediaTests {
    sealed class Mock : IMediaProvider {
        public List<MediaSession> Players=new List<MediaSession>();
        public object Target;
        public string Last;
        public int Count;
        public List<MediaSession> Sessions() {
            return new List<MediaSession>(Players);
        }
        public void Read(MediaSession s) {}
        public bool Command(MediaSession s,string action) {
            Target=s.Identity;Last=action;Count++;return true;
        }
    }

    static MediaSession Player(string app,bool playing,bool current) {
        return new MediaSession {Identity=new object(), AppId=app, Title="Night Drive", Artist="Coastal Signals",
            Playing=playing, Current=current, Position=86, Duration=228,
            CanToggle=true, CanNext=true, CanPrevious=true};
    }
    static void Check(bool value,string message) {
        if(!value) throw new Exception(message);
    }
    static void Packets() {
        var s=Player("SpotifyAB.SpotifyMusic_123!Spotify",true,true);
        var frame=MediaFrame.From(s,42,false,1,2);
        Check(frame.Packet(7)=="MD1 7 42 15 86 228 1 2|SPOTIFY|NIGHT DRIVE|COASTAL SIGNALS*A815","firmware CRC");
        Check(frame.Reply(7,"MDOK 7 42 TOGGLE*FBC9")=="TOGGLE","toggle");
        Check(frame.Reply(7,"MDOK 7 42 SOURCE*7DEA")=="SOURCE","cycle");
        Check(frame.Reply(7,"MDOK 7 42 NONE*1802")==null,"no gesture");
        Check(frame.Reply(8,"MDOK 7 42 TOGGLE*FBC9")==null,"wrong poll");
        Check(frame.Reply(7,"MDOK 7 42 TOGGLE*FBC8")==null,"bad CRC");
        Check(frame.Reply(7,Horizon.Checksum("MDOK 7 43 NEXT"))==null,"wrong token");
        Check(frame.Reply(7,Horizon.Checksum("MDOK 7 42 UNKNOWN"))==null,"unknown action");
        Check(MediaFrame.Text("Caf\u00e9 | *** \r\nB\u00e9b\u00e9",96)=="CAFE BEBE","metadata folding");
        Check(MediaFrame.Source(@"C:\Program Files\Player\Music.exe")=="MUSIC","no path leakage");
        s.Title=new String('T',150);s.Artist=new String('X',100);
        s.AppId=new String('Y',40);s.Position=s.Duration=359999;
        Check(MediaFrame.From(s,UInt32.MaxValue,true,999,999).Packet(UInt32.MaxValue).Length==238,"packet bound");
    }
    static void Choices() {
        var mock=new Mock();
        var control=new MediaController(mock);
        Check(control.Refresh(0,null).Token==0,"idle");
        var paused=Player("Chrome",false,true);
        var playing=Player("Spotify",true,false);
        var secondTab=Player("Chrome",false,false);
        mock.Players.AddRange(new[]{paused,playing,secondTab});
        var first=control.Refresh(0,null);
        Check(first.Packet(7).Contains("|SPOTIFY|"),"prefer playing over paused Windows current");
        var pinned=control.Refresh(first.Token,"SOURCE");
        Check(pinned.Packet(7).Contains(" 30 86 228 3 3|CHROME|"),"pin next");
        control.Refresh(pinned.Token,"TOGGLE");
        Check(mock.Count==1 && mock.Target==secondTab.Identity,"select exact browser session");
        var other=control.Refresh(pinned.Token,"SOURCE");
        control.Refresh(other.Token,"PREV");
        Check(mock.Count==2 && mock.Target==paused.Identity && mock.Last=="PREV","other browser session");
        control.Refresh(other.Token,"SOURCE");
        var automatic=control.Refresh(0,null);
        Check(automatic.Packet(7).Contains(" 15 86 228 2 3|SPOTIFY|"),"back to auto");
        paused.Playing=true;
        var switched=control.Refresh(automatic.Token,"NEXT");
        Check(switched.Packet(7).Contains("|CHROME|") && mock.Count==2,"drop stale command on auto switch");
        var replaced=Player("Chrome",true,true);
        mock.Players[0]=replaced;
        var replacement=control.Refresh(switched.Token,"TOGGLE");
        Check(replacement.Token!=switched.Token && mock.Count==2,"same app replacement");
        replaced.CanNext=false;
        control.Refresh(replacement.Token,"NEXT");
        Check(mock.Count==2,"unsupported skip");
        control.Refresh(replacement.Token,"UP");
        Check(mock.Count==3 && mock.Last=="UP","volume");
        control.Refresh(replacement.Token,"DOWN");
        Check(mock.Count==4 && mock.Last=="DOWN","volume down");
        pinned=control.Refresh(replacement.Token,"SOURCE");
        mock.Players.Remove(playing);
        var recovered=control.Refresh(pinned.Token,"TOGGLE");
        Check(mock.Count==4 && recovered.Packet(7).Contains("|CHROME|"),"closed pin");
        mock.Players.Clear();
        Check(control.Refresh(recovered.Token,"TOGGLE").Token==0 && mock.Count==4,"closed last session");
    }
    static void LostReplies() {
        string path=System.IO.Path.GetTempFileName();
        try {
            using(var locked=System.IO.File.Open(path,System.IO.FileMode.Open,System.IO.FileAccess.ReadWrite,System.IO.FileShare.None))
                Horizon.WriteDiagnostic(path,"WXOK");
            Horizon.WriteDiagnostic(path,"Test");
            Check(System.IO.File.ReadAllText(path).EndsWith(" Test"),"diagnostics resume after unlock");
        } finally { System.IO.File.Delete(path); }
        var misses=new List<string>();
        var usb=new Horizon.UsbStream((packet,prefix)=>{
            if(packet=="OK1") return "success";
            if(packet=="ERR") throw new System.IO.IOException();
            throw new TimeoutException();
        },misses.Add);
        for(int i=0;i<3;i++) {
            Check(usb.Request("MD1 private title","MDOK ")==null,"skip missed poll");
            Check(usb.Request("HZ1 7","OK 7 ")==null,"retain connection on two misses");
            Check(usb.Request("OK1","")=="success","good response resets counter");
        }
        Check(String.Join(",",misses)=="MD1,HZ1,MD1,HZ1,MD1,HZ1","only packet types in diagnostics");
        Check(usb.Request("WX1 48","WXOK ")==null,"weather can retry later");
        Check(usb.Request("MD1 8","MDOK ")==null,"media can retry later");
        bool reopen=false;
        try { usb.Request("MD1 9","MDOK "); } catch(TimeoutException) {reopen=true;}
        Check(reopen,"reopen when the device really stops responding");
        reopen=false;
        try { usb.Request("ERR",""); } catch(System.IO.IOException) {reopen=true;}
        Check(reopen,"propagate device removal");
    }
    static void SerialLoop() {
        var mock=new Mock();
        mock.Players.Add(Player("Spotify",true,true));
        using(var quit=new ManualResetEvent(false)) {
            var link=new MediaLink(mock,quit);
            int responses=0;
            string first=null;
            int missed=0;
            var usb=new Horizon.UsbStream((request,prefix)=>{
                string[] fields=request.Split(' ');
                Check(prefix=="MDOK "+fields[1]+" ","poll echoed");
                responses++;
                Check(UInt32.Parse(fields[1])==responses,"fresh ID after timeout");
                if(responses==1 || responses==3) throw new TimeoutException();
                if(first==null) first=Horizon.Checksum(prefix+fields[2]+" NEXT");
                return first;
            },kind=>missed++);
            for(int i=0;i<80 && responses<6;i++) {link.Poll(usb.Request);Thread.Sleep(30);}
            quit.Set();
            Check(responses>=6 && missed==2 && mock.Count==1 && mock.Last=="NEXT","single-use command through USB loop");
        }
    }

    public static int Main(string[] args) {
        Packets();Choices();LostReplies();SerialLoop();
        Console.WriteLine("Media selection, command routing, CRC, text and serial checks passed.");
        MediaProbe.Run(Array.IndexOf(args,"--live")>=0);
        return 0;
    }
}
