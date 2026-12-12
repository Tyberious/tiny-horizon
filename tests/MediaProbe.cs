using System;
using System.Threading;

internal static class MediaProbe {
    static void Timeline(bool playing,double position,double duration,double age,double rate,int seconds,int length) {
        var session=new MediaSession {Playing=playing,Position=7,Duration=120};
        WindowsMedia.SetTime(session,position,duration,age,rate);
        if(session.Position!=seconds || session.Duration!=length)
            throw new Exception("Unexpected media time for position "+position+", duration "+duration+", age "+age);
    }

    internal static void Run(bool live) {
        Timeline(true,12.5,185,4,1.5,18,185);
        Timeline(false,12.5,185,3600,1,12,185);
        Timeline(true,12,185,60,0,12,185);
        Timeline(true,184,185,1.5,1,185,185);
        Timeline(true,100,185,120,1,0,0);
        Timeline(true,70,185,-30,1,0,0);
        Timeline(true,40,0,0,1,0,0);
        Timeline(true,45,360000,0,1,0,0);
        Timeline(true,10,185,0,Double.NaN,0,0);
        Console.WriteLine("Media timeline checks passed.");
        if(!live) return;

        // Read only. No commands, volume changes, or private track information in output.
        var provider=new WindowsMedia();
        var sessions=provider.Sessions();
        Console.WriteLine("Windows sessions: {0}, playing: {1}",sessions.Count,sessions.FindAll(s=>s.Playing).Count);
        if(sessions.Count==0) return;
        var selected=sessions.Find(s=>s.Current && s.Playing) ?? sessions.Find(s=>s.Playing)
            ?? sessions.Find(s=>s.Current) ?? sessions[0];
        provider.Read(selected);
        Thread.Sleep(200);
        bool retained=provider.Sessions().Exists(s=>Object.ReferenceEquals(s.Identity,selected.Identity));
        Console.WriteLine("Session retained: {0}, title available: {1}, timeline available: {2}",
            retained,!String.IsNullOrWhiteSpace(selected.Title),selected.Duration>0);
        if(!retained) throw new Exception("Session changed during probe. Retry with one stable player.");

        // Exercise the same background thread, serialization and selection as Link.
        // The simulated board returns NONE for every poll.
        using(var stop=new ManualResetEvent(false)) {
            var link=new MediaLink(new WindowsMedia(),stop);
            try {
                string token=null;
                int replies=0;
                for(int i=0;i<20 && replies<10;i++) {
                    link.Poll((packet,prefix)=>{
                        var fields=packet.Split(' ');
                        string id=fields[2];
                        if(id=="0" || (token!=null && token!=id) || packet.Length>238)
                            throw new Exception("Player changed or unavailable during live check.");
                        token=id;replies++;
                        return Horizon.Checksum(prefix+id+" NONE");
                    });
                    Thread.Sleep(125);
                }
                if(replies<10) throw new Exception("No sustained media response.");
                Console.WriteLine("Live worker retained the same player across ten simulated USB exchanges.");
            } finally {stop.Set();}
        }
    }
}
