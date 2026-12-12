#include <cassert>
#include <string>
#include "../Horizon/protocol.h"
using namespace horizon;
using std::string;

static string frame(const string &body) {
    char suffix[6];
    snprintf(suffix,sizeof suffix,"*%04X",crc16(body.c_str()));
    return body+suffix;
}
static bool accepts(string line) {
    Media m={};
    unsigned poll;
    return parseMedia(line.data(),poll,m);
}

static Media checkProtocol() {
    // Shared with Link. The independent CRC values exercise both directions.
    char line[]="MD1 7 42 15 86 228 1 2|SPOTIFY|NIGHT DRIVE|COASTAL SIGNALS*A815";
    Media m={};
    unsigned poll;
    assert(parseMedia(line,poll,m));
    assert(poll==7 && m.token==42 && m.position==86 && m.duration==228);
    assert(m.index==1 && m.total==2 && m.has(Media::Playing) && !m.has(Media::Pinned));
    assert(!strcmp(m.source,"SPOTIFY") && !strcmp(m.title,"NIGHT DRIVE") &&
           !strcmp(m.artist,"COASTAL SIGNALS"));
    string reply="MDOK "+std::to_string(poll)+" "+std::to_string(m.token)+" ";
    assert(frame(reply+mediaCommand(Action::Toggle))=="MDOK 7 42 TOGGLE*FBC9");
    assert(frame(reply+mediaCommand(Action::Source))=="MDOK 7 42 SOURCE*7DEA");
    assert(frame(reply+mediaCommand(Action::None))=="MDOK 7 42 NONE*1802");
    assert(!accepts("MD1 7 42 15 86 228 1 2|SPOTIFY|NIGHT DRIVE|COASTAL SIGNALS*A814"));
    assert(!accepts("MD1 7 42 15 86 228 1 2|SPOTIFY|NIGHT DRIVE|COASTAL SIGNALS*A81G"));
    assert(!accepts("MD1 7 42 15 86 228 1 2|SPOTIFY|NIGHT DRIVE|COASTAL SIGNALS"));

    string prefix="MD1 4294967295 4294967295 31 359999 359999 999 999|";
    string source(20,'A'),title(96,'B'),artist(64,'C');
    string longest=frame(prefix+source+"|"+title+"|"+artist);
    assert(longest.size()==238 && longest.size()<256);
    Media max={};
    assert(parseMedia(longest.data(),poll,max));
    assert(poll==UINT32_MAX && max.token==UINT32_MAX && max.flags==31);
    assert(max.position==359999 && max.duration==359999 && max.index==999 && max.total==999);
    assert(source==max.source && title==max.title && artist==max.artist);
    assert(!accepts(frame(prefix+source+"A|X|")));
    assert(!accepts(frame(prefix+"A|"+title+"B|")));
    assert(!accepts(frame(prefix+"A|X|"+artist+"C")));

    assert(accepts(frame("MD1 1 0 0 0 0 0 0|||")));  // Windows has no active session
    assert(accepts(frame("MD1 1 0 32 0 0 0 0|||"))); // media API unavailable
    assert(accepts(frame("MD1 1 7 0 0 0 1 1|PC|A Z09.-:/%+|"))); // no timeline or artist
    const char *bad[]={
        "MD2 1 7 0 0 0 1 1|PC|X|", "MD1 0 7 0 0 0 1 1|PC|X|",
        "MD1 4294967296 7 0 0 0 1 1|PC|X|", "MD1 1 4294967296 0 0 0 1 1|PC|X|",
        "MD1 1 -1 0 0 0 1 1|PC|X|", "MD1 1 7 64 0 0 1 1|PC|X|",
        "MD1 1 7 32 0 0 1 1|PC|X|", "MD1 1 0 1 0 0 0 0|||",
        "MD1 1 0 0 0 0 1 1|PC|X|", "MD1 1 0 0 0 0 0 0||X|",
        "MD1 1 7 0 1 0 1 1|PC|X|", "MD1 1 7 0 0 360000 1 1|PC|X|",
        "MD1 1 7 0 0 0 0 1|PC|X|", "MD1 1 7 0 0 0 2 1|PC|X|",
        "MD1 1 7 0 0 0 1 1000|PC|X|", "MD1 1 7 0 0 0 1 1||X|",
        "MD1 1 7 0 0 0 1 1|PC||", "MD1 1 7 0 0 0 1 1|PC|X",
        "MD1 1 7 0 0 0 1 1|PC|X|Y|Z", "MD1 1 7 0 0 0 1 1|pc|X|",
        "MD1 1 7 0 0 0 1 1|PC|X*Y|", "MD1 1 7 0 0 0 1 1|PC|X|\xC3\xA9",
        "MD1 1 7 0 0 0 1 1|PC|X\nY|", "MD1 1 7 0 0 0 1 1|PC|X|[A]"
    };
    for(auto body:bad) assert(!accepts(frame(body)));
    return m;
}

static void checkGestures(Media m) {
    m.received=1000;
    Gesture g;
    auto touch=[&](int x,int y,int dx=0,int dy=0,unsigned ms=100) {
        g.begin(x,y,1000,m.token);
        g.move(x+dx,y+dy);
        return g.release(1000+ms,true,m);
    };
    assert(touch(347,66)==Action::Previous);
    assert(touch(445,66,4,2)==Action::Toggle);
    assert(touch(543,66)==Action::Next);
    assert(touch(70,24)==Action::Source && touch(150,139)==Action::Source);
    assert(touch(70,60)==Action::None && touch(150,116)==Action::None);
    assert(touch(401,66,-3)==Action::None); // ends outside the same button
    assert(touch(445,66,19)==Action::None && touch(445,66,0,0,501)==Action::None);
    assert(touch(445,66,-40,6)==Action::Forward);
    assert(touch(445,66,40,0,800)==Action::Back);
    assert(touch(445,66,0,0,651)==Action::Brightness);
    assert(touch(445,66,0,-32)==Action::Up && touch(445,66,0,32)==Action::Down);
    assert(touch(445,66,42,60,800)==Action::Down);
    assert(touch(445,66,40,40)==Action::None);
    g.begin(445,66,1000,m.token);
    g.move(543,66); g.move(445,66);
    assert(g.release(1200,true,m)==Action::None); // a drag returning to its start
    g.begin(445,66,1000,m.token);
    assert(g.release(1100,false,m)==Action::None);
    g.move(445,10);
    assert(g.release(1100,false,m)==Action::None);
    assert(m.fresh(3999) && !m.fresh(4000));
    g.begin(445,66,3900,m.token);
    assert(g.release(4000,true,m)==Action::None); // expired mid-tap
    g.begin(445,66,1000,m.token);
    ++m.token;
    assert(g.release(1100,true,m)==Action::None); // changed player
    m.total=1; m.flags=Media::Playing;
    assert(touch(70,24)==Action::None && touch(150,139)==Action::None);
    assert(touch(347,66)==Action::None && touch(445,66)==Action::None && touch(543,66)==Action::None);
    m.token=0;
    assert(touch(445,66,0,55)==Action::None);
    assert(touch(445,66,-50)==Action::Forward && touch(445,66,0,0,700)==Action::Brightness);
}

static void checkPending() {
    PendingAction p;
    p.put(Action::Toggle,42,1000);
    assert(p.take(42,1899)==Action::Toggle && p.take(42,1899)==Action::None);
    p.put(Action::Next,42,2000);
    assert(p.take(42,2900)==Action::None);
    p.put(Action::Source,42,3000);
    assert(p.take(43,3010)==Action::None && p.take(42,3020)==Action::None);
    p.put(Action::Up,42,UINT32_MAX-50);
    assert(p.take(42,50)==Action::Up); // millis() rollover
}

static void checkTitlePan() {
    State s;
    s.page=4;
    Media m={};
    m.token=42;m.flags=Media::Playing|Media::CanToggle;
    m.duration=228;m.index=m.total=1;
    strcpy(m.source,"PC");strcpy(m.title,"A LONG DRIVE THROUGH THE MOUNTAINS");
    strcpy(m.artist,"COASTAL SIGNALS");
    const uint32_t start=UINT32_MAX-1000;
    assert(s.updateMedia(m,start));
    static uint16_t sky[W*H],frame[W*H],reference[W*H];
    Canvas{sky}.landscape(false,0,true);
    Canvas c{frame};
    assert(c.width(track,m.title)>400);
    assert(s.titleStep(start+900)==0 && s.titleStep(start+933)==1);
    for(unsigned t=125;t<=2500;t+=125) {
        m.position=t/1000;
        assert(!s.updateMedia(m,start+t));
    }
    assert(s.titleStep(start+2500)==48);

    // Compare the actual media frame to a short title at the same instant.
    // Only the title strip may differ, including when it cuts through a glyph.
    const uint32_t now=start+2500;
    s.sample(now,{});
    s.paint(c,now,sky);
    assert(s.titleMoving);
    State still=s;
    strcpy(still.media.title,"NIGHT DRIVE");
    still.paint(Canvas{reference},now,sky);
    assert(!still.titleMoving);
    int changed=0;
    for(int y=0;y<H;++y) for(int x=0;x<W;++x)
        if(frame[y*W+x]!=reference[y*W+x]) {
            assert(x>=24 && x<300 && y>=36 && y<78);
            ++changed;
        }
    assert(changed>100);
    // The center of the clipped title must equal an unclipped print at the same offset.
    memcpy(reference,sky,sizeof sky);
    Canvas{reference}.printAt(24-96,69,track,m.title,snow);
    for(int y=38;y<75;y++) for(int x=24;x<300;x++)
        assert(frame[y*W+x]==reference[y*W+x]);

    ++m.token;
    assert(s.updateMedia(m,now+100) && s.titleStart==now+100);
    strcpy(m.title,"A DIFFERENT SONG WITH A LONG TITLE");
    assert(s.updateMedia(m,now+200) && s.titleStart==now+200);
    strcpy(m.artist,"ANOTHER ARTIST");
    assert(s.updateMedia(m,now+300) && s.titleStart==now+300);
    assert(s.updateMedia(m,now+3300) && s.titleStart==now+3300);
    memset(m.title,'W',96); m.title[96]=0;
    assert(s.updateMedia(m,now+3400));
    for(const char *title:{"THE LAST TRAIN HOME","COASTAL LIGHTS AT NIGHT",static_cast<const char*>(m.title)}) {
        int steps=(c.width(track,title)+49)/2;
        // Compare consecutive frames at the join and around both copies.
        for(int step:{1,steps-120,steps-1,steps,steps+1}) {
            uint32_t at=s.titleStart+900+33*step;
            memset(frame,0,sizeof frame);memset(reference,0,sizeof reference);
            s.drawTitle(Canvas{reference},at-33,title);
            s.drawTitle(c,at,title);
            for(int y=36;y<78;++y) for(int x=0;x<W;++x) {
                if(x<24 || x>=300) assert(!frame[y*W+x]);
                else if(x<298) assert(frame[y*W+x]==reference[y*W+x+2]);
            }
        }
    }
}

int main() {
    checkGestures(checkProtocol());
    checkPending();
    checkTitlePan();
    puts("Media packets, controls, gestures, title panning, source changes and expiry OK");
}
