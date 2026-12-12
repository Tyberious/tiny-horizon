using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Foundation;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

// Owned by Link's media worker. Neither the tray UI nor the USB worker waits on a player.
internal sealed class WindowsMedia : IMediaProvider {
    Manager manager;

    // Use IAsyncOperation directly so the built-in compiler needs no Windows SDK.
    static T Result<T>(IAsyncOperation<T> operation) {
        if(operation.Status==AsyncStatus.Started) {
            var done=new TaskCompletionSource<bool>();
            operation.Completed=delegate {done.TrySetResult(true);};
            if(!done.Task.Wait(650)) {
                operation.Cancel();
                throw new TimeoutException();
            }
        }
        try {return operation.GetResults();}
        finally {operation.Close();}
    }

    public List<MediaSession> Sessions() {
        if(manager==null) manager=Result(Manager.RequestAsync());
        var list=new List<MediaSession>();
        Session current;
        IReadOnlyList<Session> sessions;
        try {
            sessions=manager.GetSessions();
            current=manager.GetCurrentSession();
        } catch {
            manager=null;
            throw;
        }
        string currentId=current==null?null:current.SourceAppUserModelId;
        int matches=0;
        MediaSession candidate=null;
        foreach(var player in sessions) {
            try {
                string id=player.SourceAppUserModelId;
                bool sameApp=!String.IsNullOrEmpty(currentId) && id==currentId;
                if(sameApp) matches++;
                var info=player.GetPlaybackInfo();
                bool playing=info.PlaybackStatus==Status.Playing;
                if(!playing && info.PlaybackStatus!=Status.Paused && info.PlaybackStatus!=Status.Stopped)
                    continue;
                var controls=info.Controls;
                var session=new MediaSession {
                    Identity=player, AppId=id, Current=Object.ReferenceEquals(player,current), Playing=playing,
                    CanPrevious=controls.IsPreviousEnabled, CanNext=controls.IsNextEnabled,
                    CanToggle=controls.IsPlayPauseToggleEnabled ||
                        (playing?controls.IsPauseEnabled:controls.IsPlayEnabled)
                };
                list.Add(session);
                if(sameApp) candidate=session;
            } catch(Exception) {
                // A session can disappear between enumeration and GetPlaybackInfo.
            }
        }
        // Windows may wrap the current player in a separate object. Never collapse
        // multiple browser sessions into one identity just because they share an app.
        if(matches==1 && candidate!=null) candidate.Current=true;
        return list;
    }

    public void Read(MediaSession session) {
        var player=(Session)session.Identity;
        session.Title=session.Artist="";
        session.Position=session.Duration=0;
        try {
            var properties=Result(player.TryGetMediaPropertiesAsync());
            session.Title=properties.Title;
            session.Artist=String.IsNullOrWhiteSpace(properties.Artist)?properties.AlbumArtist:properties.Artist;
        } catch(Exception) {
            // A slow player or missing metadata should leave its controls available.
        }
        try {
            var info=player.GetPlaybackInfo();
            var line=player.GetTimelineProperties();
            SetTime(session, (line.Position-line.StartTime).TotalSeconds,
                (line.EndTime-line.StartTime).TotalSeconds, (DateTimeOffset.UtcNow-line.LastUpdatedTime).TotalSeconds,
                info.PlaybackRate.GetValueOrDefault(1.0));
        } catch(Exception) {
            // Live streams and some browsers have no usable timeline.
        }
    }

    internal static void SetTime(MediaSession session,double position,double duration,double age,double rate) {
        session.Position=session.Duration=0;
        if(duration<1 || duration>=360000 || position<0 || position>duration) return;
        if(session.Playing) {
            if(age< -2 || age>360000 || Double.IsNaN(rate) || Double.IsInfinity(rate)) return;
            position+=Math.Max(age,0)*rate;
            if(position< -2 || position>duration+2) return;
        }
        session.Duration=(int)duration;
        session.Position=(int)Math.Max(0,Math.Min(position,duration));
    }

    public bool Command(MediaSession session,string action) {
        if(action=="UP" || action=="DOWN") return Volume(action=="UP");
        var player=session==null?null:session.Identity as Session;
        if(player==null) return false;
        var info=player.GetPlaybackInfo();
        var controls=info.Controls;
        if(action=="PREV") return controls.IsPreviousEnabled && Result(player.TrySkipPreviousAsync());
        if(action=="NEXT") return controls.IsNextEnabled && Result(player.TrySkipNextAsync());
        if(action!="TOGGLE") return false;
        if(controls.IsPlayPauseToggleEnabled) return Result(player.TryTogglePlayPauseAsync());
        if(info.PlaybackStatus==Status.Playing) return controls.IsPauseEnabled && Result(player.TryPauseAsync());
        return controls.IsPlayEnabled && Result(player.TryPlayAsync());
    }

    // Only system volume uses a global key. Send the down/up pair together.
    [StructLayout(LayoutKind.Explicit,Size=40)] // Win32 INPUT, 64-bit Link
    struct KeyInput {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public ushort key;
        [FieldOffset(12)] public uint flags;
    }
    [DllImport("user32.dll")]
    static extern uint SendInput(uint count,KeyInput[] inputs,int size);

    static bool Volume(bool up) {
        const ushort volumeUp=0xaf, volumeDown=0xae;
        var press=new KeyInput {type=1, key=up?volumeUp:volumeDown};
        var release=press;
        release.flags=2;
        return SendInput(2,new[]{press,release},Marshal.SizeOf(press))==2;
    }
}
