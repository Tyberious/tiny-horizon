#include <cassert>
#include "../Horizon/protocol.h"
using namespace horizon;
static uint16_t pixels[W*H], sky[W*H];

static void checkLandscape() {
    Canvas{sky}.landscape(false);
    int codes[]={0,61,71};
    for(int code:codes) for(int pass=0;pass<4;pass++) {
        Canvas{pixels}.landscape(pass&1,code,pass&2);
        // The right bank is outside the text gradient. Its silhouette must
        // survive the sky color, weather tint, star count and media sun.
        for(int y=0;y<H;y++) for(int x=391;x<W;x++) {
            int k=y*W+x;
            assert((sky[k]==sky[W*H-1])==(pixels[k]==pixels[W*H-1]));
        }
    }
}
int main() {
    checkLandscape();
    unsigned seq,epoch; Sample sample;
    char packet[]="HZ1 2 1797069295 14 43 11 44 86 46*F667";
    assert(parse(packet,seq,epoch,sample) && sample.cpu==14 && sample.vram==46 && seq==2);
    char bad[]="HZ1 2 1797069295 14 43 11 44 86 47*F667";
    assert(!parse(bad,seq,epoch,sample));
    State s;
    char weather[96]="WX1 43 0 1 6 56 32 63 47 44 71 50 36 3 41 29";
    unsigned crc=crc16(weather);
    snprintf(weather+strlen(weather),6,"*%04X",crc);
    assert(parseWeather(weather,s.wx) && s.wx.temp==43 && s.wx.next[0].code==63);
    s.weatherTime=2000;
    s.clockSet=true;
    s.local.tm_hour=10; s.local.tm_min=28; s.local.tm_sec=32;
    s.local.tm_wday=6;s.local.tm_mon=11;s.local.tm_mday=12;
    for(int i=0;i<62;i++) s.sample(i*1000,{12+(i*7%19)+(i%13==0?44:0),38+i/10,5+(i*3%12)+(i%8==0?42:0),44+i/14,65+i%10*4,35+i/12});
    assert(s.count==60 && s.live(61000) && !s.live(67000));
    Media &m=s.media;
    m.token=42; m.received=61000; m.index=1; m.total=2;
    m.flags=Media::Playing|Media::CanToggle|Media::CanPrevious|Media::CanNext;
    m.position=86; m.duration=228;
    strcpy(m.source,"SPOTIFY"); strcpy(m.title,"NIGHT DRIVE"); strcpy(m.artist,"COASTAL SIGNALS");
    struct Scene {int page,code,day; unsigned now;} scenes[]={
        {0,0,1,61000}, {4,0,1,61000}, {1,0,1,61000}, {2,0,1,61000}, {3,0,1,61000},
        {0,0,0,61000}, {4,0,0,61000}, {0,63,1,61000}, {0,71,0,61000}, {0,2,1,61000},
        {1,0,1,68000}
    };
    FILE* f=fopen("preview.rgb","wb"); assert(f);
    for(auto scene:scenes) {
        s.page=scene.page;
        s.wx.daylight=scene.day; s.wx.code=scene.code;
        s.local.tm_hour=scene.day?10:23;
        Canvas{sky}.landscape(!scene.day,scene.code,s.page==4);
        if(s.page==4 && !scene.day) {
            m.flags=Media::CanToggle|Media::Pinned; m.index=2;
            strcpy(m.source,"EDGE"); strcpy(m.title,"SLOW ORBIT"); strcpy(m.artist,"THE LOW LIGHTS");
        }
        s.paint(Canvas{pixels},scene.now,sky);
        if(s.page==4) assert(pixels[66*W+445]==pack(scene.day?0xfff1ba:ink));
        for(auto p:pixels) {
            RGB c=unpack(p);
            fputc(c>>16,f);fputc(c>>8,f);fputc(c,f);
        }
    }
    fclose(f);
    s.page=0; s.swipe(0); assert(s.page==0);
    s.swipe(75); assert(s.page==3);
    s.swipe(-200); assert(s.page==0);
    int order[]={4,1,2,3,0};
    for(int id:order) {s.swipe(-41); assert(s.page==id);}
    s.swipe(-39); assert(s.page==0);
    s.swipe(-40); assert(s.page==4);
    Canvas{sky}.landscape(false,0,true);
    m.duration=m.position=0;
    s.paint(Canvas{pixels},61000,sky);
    assert(pixels[116*W+26]==sky[116*W+26]);
    s.paint(Canvas{pixels},65000,sky);
    assert(pixels[66*W+445]==sky[66*W+445]); // stale media must hide controls
    assert(!s.fresh(1900000) && s.fresh(300000));
    puts("Swipes, media, landscape, clock, sample and weather protocol, expiry and offline states OK");
}
