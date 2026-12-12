#include <cassert>
#include "../Horizon/protocol.h"
using namespace horizon;
static uint16_t pixels[W*H], sky[W*H];
int main() {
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
    Canvas{sky}.landscape(false);
    FILE* f=fopen("preview.rgb","wb"); assert(f);
    for(int i=0;i<9;i++) {
        if(i>=4) {
            s.wx.daylight=(i!=4 && i!=6);
            s.wx.code=i==5?63:i==6?71:i==7?2:0;
            s.local.tm_hour=s.wx.daylight?10:23;
            Canvas{sky}.landscape(!s.wx.daylight,s.wx.code);
        }
        s.page=i<4?i:i==8?1:0;
        s.paint(Canvas{pixels},i==8?68000:61000,sky);
        for(auto p:pixels) {
            RGB c=unpack(p);
            fputc(c>>16,f);fputc(c>>8,f);fputc(c,f);
        }
    }
    fclose(f);
    s.page=0; s.swipe(0); assert(s.page==0);
    s.swipe(75); assert(s.page==3);
    s.swipe(-200); assert(s.page==0);
    s.swipe(-41); assert(s.page==1);
    assert(!s.fresh(1900000) && s.fresh(300000));
    puts("Swipes, clock, sample and weather protocol, expiry and offline states OK");
}
