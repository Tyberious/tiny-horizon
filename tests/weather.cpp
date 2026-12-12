#include "../Horizon/dashboard.h"
using namespace horizon;
static uint16_t frame[W*H],sky[W*H];
constexpr int width=1352,height=936;
static uint16_t sheet[width*height];
int main(){
    struct Scene {const char *label;int code,temp,hour;} scenes[]={
        {"CLEAR",0,43,10},{"PARTLY CLOUDY",2,56,13},
        {"OVERCAST",3,48,14},{"FOG",45,38,8},
        {"RAIN",63,47,12},{"THUNDERSTORM",95,64,16},
        {"SNOW",71,28,9},{"MOONLIGHT",0,34,22}
    };
    for(auto &p:sheet) p=pack(0x111827);
    for(int i=0;i<8;i++){
        auto scene=scenes[i];
        State s; s.clockSet=true;s.local.tm_mon=11;s.local.tm_mday=12;s.local.tm_wday=6;
        s.local.tm_hour=scene.hour;s.local.tm_min=28;s.local.tm_sec=36;
        s.weatherTime=1; s.wx.temp=scene.temp;s.wx.code=scene.code;s.wx.daylight=scene.hour<19;
        Canvas c{frame};
        int x=24+(i%2)*664,y=12+(i/2)*226;
        c.box(0,0,W,38,0x111827);
        c.disk(7,18,4,i==7?iris:i<2?amber:ice);
        c.printAt(23,24,small,scene.label,snow,2);
        for(int j=0;j<38;j++) memcpy(sheet+(y+j)*width+x,frame+j*W,W*2);
        Canvas{sky}.landscape(!s.wx.daylight,scene.code);
        s.paint(c,24050,sky);
        for(int j=0;j<H;j++) memcpy(sheet+(y+j+38)*width+x,frame+j*W,W*2);
    }
    FILE* f=fopen("weather.rgb","wb"); if(!f) return 1;
    for(auto p:sheet){RGB c=unpack(p);fputc(c>>16,f);fputc(c>>8,f);fputc(c,f);}
    fclose(f);
}
