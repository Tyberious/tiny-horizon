using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

internal sealed class MediaSession {
    public object Identity;
    public string AppId,Title,Artist;
    public bool Current,Playing,CanToggle,CanPrevious,CanNext;
    public int Position,Duration;
}

internal interface IMediaProvider {
    List<MediaSession> Sessions();
    void Read(MediaSession session);
    bool Command(MediaSession session,string action);
}

// Immutable once handed to the serial thread. Keep private titles out of status files.
internal sealed class MediaFrame {
    internal readonly uint Token;
    readonly string body;
    internal static readonly MediaFrame Idle=new MediaFrame(0,"0 0 0 0 0|||");
    internal static readonly MediaFrame Unavailable=new MediaFrame(0,"32 0 0 0 0|||");

    MediaFrame(uint token,string fields) {Token=token;body=fields;}

    // Same repertoire as assets/glyphs.py. Never let metadata add a USB field or line.
    internal static string Text(string input,int limit) {
        if(String.IsNullOrEmpty(input)) return "";
        string value;
        try {value=input.Normalize(NormalizationForm.FormD).ToUpperInvariant();}
        catch(ArgumentException) {return "";}
        var b=new StringBuilder(limit);
        foreach(char c in value) {
            if(b.Length==limit) break;
            if(Char.GetUnicodeCategory(c)==UnicodeCategory.NonSpacingMark) continue;
            if((c>='A' && c<='Z') || (c>='0' && c<='9') || ".-:/%+".IndexOf(c)>=0) b.Append(c);
            else if(c=='\u2013' || c=='\u2014') b.Append('-');
            else if(b.Length>0 && b[b.Length-1]!=' ') b.Append(' ');
        }
        return b.ToString().TrimEnd();
    }

    internal static string Source(string app) {
        string id=(app??"").ToUpperInvariant();
        // Win32 file paths and packaged app IDs should never appear in full.
        id=id.Substring(Math.Max(id.LastIndexOf('\\'),id.LastIndexOf('/'))+1);
        if(id.Contains("SPOTIFY")) return "SPOTIFY";
        if(id.Contains("MSEDGE") || id.Contains("MICROSOFTEDGE")) return "EDGE";
        if(id.Contains("CHROME")) return "CHROME";
        if(id.Contains("FIREFOX")) return "FIREFOX";
        if(id.Contains("BRAVE")) return "BRAVE";
        if(id.Contains("APPLE") && id.Contains("MUSIC")) return "APPLE MUSIC";
        if(id.Contains("ZUNEMUSIC") || id.Contains("WMPLAYER")) return "MEDIA PLAYER";
        if(id.Contains("VLC")) return "VLC";
        if(id.Contains("YOUTUBE")) return "YOUTUBE";
        if(id.Contains("FOOBAR2000")) return "FOOBAR2000";
        if(id.Contains("TIDAL")) return "TIDAL";
        if(id.EndsWith(".EXE",StringComparison.Ordinal)) id=id.Substring(0,id.Length-4);
        int separator=id.IndexOfAny(new[]{'_','!'});
        if(separator>=0) id=id.Substring(0,separator);
        id=Text(id.Substring(id.LastIndexOf('.')+1),20);
        return id.Length>0?id:"WINDOWS";
    }

    internal static MediaFrame From(MediaSession s,uint token,bool pinned,int index,int total) {
        int flags=(s.Playing?1:0)|(s.CanToggle?2:0)|(s.CanPrevious?4:0)|(s.CanNext?8:0)|(pinned?16:0);
        string title=Text(s.Title,96);
        return new MediaFrame(token,String.Format(CultureInfo.InvariantCulture,
            "{0} {1} {2} {3} {4}|{5}|{6}|{7}",flags,s.Position,s.Duration,index,total,
            Source(s.AppId),title.Length==0?"UNTITLED":title,Text(s.Artist,64)));
    }

    static string Id(uint poll,uint token) {
        return poll.ToString(CultureInfo.InvariantCulture)+" "+token.ToString(CultureInfo.InvariantCulture)+" ";
    }
    internal string Packet(uint poll) {return Horizon.Checksum("MD1 "+Id(poll,Token)+body);}
    internal string Reply(uint poll,string response) {
        string prefix="MDOK "+Id(poll,Token);
        if(Token==0 || response==null || !response.StartsWith(prefix,StringComparison.Ordinal) ||
           response.Length<prefix.Length+6) return null;
        string action=response.Substring(prefix.Length,response.Length-prefix.Length-5);
        switch(action) {
            case "PREV": case "NEXT": case "TOGGLE": case "SOURCE": case "UP": case "DOWN":
                return Horizon.Checksum(prefix+action)==response?action:null;
            default: return null;
        }
    }
}

// All provider calls and session references stay on one background thread.
internal sealed class MediaController {
    readonly IMediaProvider provider;
    object selected,pinned,anchor;
    uint generation;
    internal MediaController(IMediaProvider source) {provider=source;}

    static int Find(List<MediaSession> list,object identity) {
        return list.FindIndex(s=>Object.ReferenceEquals(s.Identity,identity));
    }
    int Choose(List<MediaSession> list) {
        int pin=Find(list,pinned);
        if(pin>=0 && list.Count>1) return pin;
        pinned=anchor=null;
        int current=list.FindIndex(s=>s.Current), previous=Find(list,selected);
        if(current>=0 && list[current].Playing) return current;
        if(previous>=0 && list[previous].Playing) return previous;
        int playing=list.FindIndex(s=>s.Playing);
        if(playing>=0) return playing;
        if(previous>=0) return previous;
        return current>=0?current:0;
    }

    internal void Reset() {selected=pinned=anchor=null;}

    internal MediaFrame Refresh(uint token,string action) {
        var list=provider.Sessions();
        if(list.Count==0) {Reset();return MediaFrame.Idle;}
        if(list.Count>999) list.RemoveRange(999,list.Count-999);
        int index=Choose(list);
        // Re-enumerate immediately before dispatch. An old tap cannot target a
        // replacement session, even if it has precisely the same app name.
        if(action!=null && token==generation && selected!=null &&
           Object.ReferenceEquals(selected,list[index].Identity)) {
            var s=list[index];
            if(action=="SOURCE" && list.Count>1) {
                if(pinned==null) anchor=selected;
                index=(index+1)%list.Count;
                if(Find(list,anchor)<0 || Object.ReferenceEquals(anchor,list[index].Identity)) {
                    anchor=pinned=null;
                    index=Choose(list);
                } else pinned=list[index].Identity;
            } else if((action=="TOGGLE" && s.CanToggle) || (action=="PREV" && s.CanPrevious) ||
                      (action=="NEXT" && s.CanNext) || action=="UP" || action=="DOWN") {
                provider.Command(s,action);
            }
        }
        var match=list[index];
        if(!Object.ReferenceEquals(match.Identity,selected)) {
            selected=match.Identity;
            if(++generation==0) ++generation;
        }
        provider.Read(match);
        return MediaFrame.From(match,generation,pinned!=null,index+1,list.Count);
    }
}

internal sealed class MediaLink {
    readonly AutoResetEvent wake=new AutoResetEvent(false);
    readonly WaitHandle quit;
    readonly object gate=new object();
    readonly MediaController controller;
    MediaFrame latest;
    int requested,updated,queued;
    string command;
    uint token,poll;

    internal MediaLink(IMediaProvider source,WaitHandle stop) {
        quit=stop;
        controller=new MediaController(source);
        var thread=new Thread(Work);
        thread.IsBackground=true;
        thread.Start();
    }
    static uint Age(int then) {return unchecked((uint)(Environment.TickCount-then));}

    // Called only while the display is showing Now Playing. A one-use poll ID
    // ties each response to one exchange, in addition to the session token.
    internal void Poll(Func<string,string,string> exchange) {
        MediaFrame frame;
        lock(gate) {
            requested=Environment.TickCount;
            if(latest==null || Age(updated)>2500) {
                wake.Set();
                if(latest==null) return;
                frame=MediaFrame.Unavailable;
            } else frame=latest;
        }
        if(++poll==0) ++poll;
        string response=exchange(frame.Packet(poll),"MDOK "+poll.ToString(CultureInfo.InvariantCulture)+" ");
        string action=frame.Reply(poll,response);
        if(action==null) return;
        lock(gate) {
            if(command!=null || latest==null || latest.Token!=frame.Token) return;
            token=frame.Token;command=action;queued=Environment.TickCount;
        }
        wake.Set();
    }

    void Work() {
        WaitHandle[] signals={quit,wake};
        int timeout=Timeout.Infinite;
        while(WaitHandle.WaitAny(signals,timeout)!=0) {
            string action;
            uint session;
            lock(gate) {
                if(Age(requested)>1500) {
                    latest=null;command=null;
                    controller.Reset();
                    timeout=Timeout.Infinite;
                    continue;
                }
                action=Age(queued)<750?command:null;
                session=token;command=null;
            }
            MediaFrame next;
            try { next=controller.Refresh(session,action); }
            catch(Exception) {
                controller.Reset();
                next=MediaFrame.Unavailable;
            }
            lock(gate) {latest=next;updated=Environment.TickCount;}
            timeout=action!=null?125:next.Token==0?1000:500;
        }
    }
}
