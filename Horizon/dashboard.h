#pragma once
#include <stdint.h>
#include <stdio.h>
#include <math.h>
#include <string.h>
#include <time.h>
#include "glyphs.h"
#include "media.h"

namespace horizon {
using RGB = uint32_t;
constexpr int W=640, H=172;
// The USB protocol keeps the original page numbers, even with Media next to Clock.
constexpr int pageOrder[]={0,4,1,2,3};
constexpr int pageCount=sizeof pageOrder/sizeof pageOrder[0];
constexpr RGB snow=0xf4f7ff, muted=0x9aadc7, ink=0x081326, mint=0x58edcc,
              iris=0xbba3ff, amber=0xffbc74, ice=0x6dcfff;
inline int bound(int n,int a,int b) {return n<a?a:n>b?b:n;}
inline RGB mixRGB(RGB a, RGB b, int n) {
    n=bound(n,0,256);
    return ((((a&0xff00ff)*(256-n)+(b&0xff00ff)*n)>>8)&0xff00ff)
         | ((((a&0xff00)*(256-n)+(b&0xff00)*n)>>8)&0xff00);
}
inline uint16_t pack(RGB c) {return ((c>>8)&0xf800)|((c>>5)&0x7e0)|((c>>3)&31);}
inline RGB unpack(uint16_t c) {return ((c&0xf800)<<8)|((c&0x7e0)<<5)|((c&31)<<3);}

struct Canvas {
    uint16_t *buf;
    void dot(int x,int y,RGB c) {
        if ((unsigned)x<W && (unsigned)y<H) buf[y*W+x]=pack(c);
    }
    void blend(int x,int y,RGB c,int a) {
        if ((unsigned)x<W && (unsigned)y<H) dot(x,y,mixRGB(unpack(buf[y*W+x]),c,a));
    }
    void box(int x,int y,int w,int h,RGB c) {
        for(int j=y;j<y+h;++j) for(int i=x;i<x+w;++i) dot(i,j,c);
    }
    void disk(int x,int y,int r,RGB c) {
        for(int j=-r;j<=r;++j) for(int i=-r;i<=r;++i)
            if(i*i+j*j<=r*r) dot(x+i,y+j,c);
    }
    void stroke(int x,int y,int u,int v,int radius,RGB c) {
        int steps=abs(x-u)+abs(y-v)+1;
        for(int i=0;i<=steps;++i) disk(x+(u-x)*i/steps,y+(v-y)*i/steps,radius,c);
    }
    void pill(int x,int y,int w,int h,RGB c) {
        int r=h/2;
        box(x+r,y,w-2*r,h,c);
        disk(x+r,y+r,r,c); disk(x+w-r,y+r,r,c);
    }
    const Glyph &glyph(const Font &f,char ch) {
        return f.glyphs[(ch>=' ' && ch<='Z'?ch:' ')-32];
    }
    int width(const Font &f,const char *s,int spacing=0) {
        int n=0;
        while(*s) n+=glyph(f,*s++).advance+spacing;
        return n?n-spacing:0;
    }
    int printAt(int x,int baseline,const Font &f,const char *s,RGB c,int spacing=0,
                int left=0,int right=W) {
        for(;*s;s++) {
            const Glyph &g=glyph(f,*s);
            const Glyph &zero=f.glyphs['0'-32];
            int offset=(*s==':' && &f==&big)?zero.y+(zero.h-g.h)/2:g.y;
            const uint8_t *p=f.data+g.offset;
            int origin=x+g.x;
            if(origin<right && origin+g.w>left) {
                int first=origin<left?left-origin:0;
                int end=origin+g.w>right?right-origin:g.w;
                for(int j=0;j<g.h;++j) for(int i=first;i<end;++i) {
                    int k=j*g.w+i;
                    int a=(p[k/2]>>((k&1)?0:4))&15;
                    if(a) blend(origin+i,baseline+offset+j,c,a==15?256:a*17);
                }
            }
            x+=g.advance+spacing;
        }
        return x;
    }
    void center(int x,int y,const Font &f,const char *s,RGB c,int spacing=0) {
        printAt(x-width(f,s,spacing)/2,y,f,s,c,spacing);
    }
    int fit(int x,int baseline,const Font &f,const char *s,RGB c,int limit) {
        if(width(f,s)<=limit) return printAt(x,baseline,f,s,c);
        char text[100];
        size_t n=0;
        limit-=width(f,"...");
        while(s[n] && n<sizeof(text)-4 && (limit-=glyph(f,s[n]).advance)>=0) {
            text[n]=s[n]; ++n;
        }
        while(n && text[n-1]==' ') --n;
        strcpy(text+n,"...");
        return printAt(x,baseline,f,text,c);
    }

    // Layered ridgelines, lake and pines, drawn once per change of light.
    void landscape(bool night,int code=0,bool media=false) {
        unsigned seed=5123;
        auto rnd=[&](int n){seed=1664525*seed+1013904223;return int((seed>>9)%n);};
        RGB top=night?0x111842:0x35449c, mid=night?0x4455a0:0xee7c89;
        RGB horizon=night?0x77ccec:0xffce85, light=night?0xd9fbff:0xfff1ba;
        bool covered=code>=3;
        if(covered) {
            top=night?0x0c1733:0x344470;
            mid=night?0x2c4369:0x788caa;
            horizon=night?0x697892:0xe2cbd4;
        }
        for(int y=0;y<H;y++) {
            RGB c=y<65?mixRGB(top,mid,y*4):y<111?mixRGB(mid,horizon,(y-65)*6):
                  mixRGB(mid,0x152045,(y-111)*4);
            box(0,y,W,1,c);
        }
        for(int i=0;i<(covered?0:night?115:25);i++) {
            int x=rnd(W),y=rnd(night?79:38);
            blend(x,y,snow,80+rnd(176));
            if(i%11==0) {blend(x,y-1,snow,150);blend(x,y+1,snow,150);
                          blend(x-1,y,snow,150);blend(x+1,y,snow,150);}
        }
        // Restore the clear-day seed after the stars so terrain never changes with the sky.
        seed=0xBEBB8890u;
        const int sy=media?73:night?44:75;
        if(media || !covered) for(int j=-67;j<=67;j++) for(int i=-67;i<=67;i++) {
            int d=i*i+j*j;
            if(d<4489) blend(445+i,sy+j,light,(4489-d)/58);
            bool crescent=night && (i-9)*(i-9)+(j+8)*(j+8)<=361;
            if(media?d<1225:(d<(night?441:1024) && !crescent))
                dot(445+i,sy+j,light);
        }
        for(int k=0;k<24;k++) {
            int x=230+rnd(400), y=25+rnd(60);
            for(int i=0;i<8+rnd(37);i++) blend(x+i,y,light,night?22:60);
        }
        const int ridge[][17]={
          {80,70,84,62,68,82,69,58,79,62,82,95,76,54,72,58,66},
          {75,89,69,90,103,85,72,83,55,82,99,104,93,81,68,92,66},
          {98,81,76,85,100,108,91,79,95,108,111,112,109,100,86,65,59}};
        const RGB colors[]={night?0x48538fU:0xb45e85U,night?0x293971U:0x623f77U,0x18264c};
        for(int k=0;k<3;++k) {
            int jitter=0;
            for(int x=0;x<W;x++){
                int i=x/40;
                jitter=bound(jitter+rnd(3)-1,-3,3);
                int y=ridge[k][i]+(ridge[k][i+1]-ridge[k][i])*(x%40)/40+jitter;
                box(x,y,1,113-y,colors[k]);
            }
        }
        for(int i=0;i<630;i++){
            int x=rnd(W),y=113+rnd(59);
            RGB c=abs(x-445)<rnd(26)+(y-113)/3?(covered?horizon:light):0x171843;
            for(int j=0;j<rnd(16)+3;j++) blend(x+j,y,c,40+rnd(121));
        }
        for(int x=0;x<W;x++){
            int y=bound(110+(x-267)/3,90,175);
            if(x>475) y=165-(x-475)*2/5;
            y+=rnd(4);
            box(x,y,1,H-y,0x08132b);
            if(y<160 && rnd(6)==0) {
                int h=rnd(32)+10+(x>555?19:0);
                for(int j=0;j<h;j++){
                    int r=j/7+j%7/3;
                    box(x-r,y-h+j,2*r+1,1,0x08132b);
                }
            }
        }
        for(int x=0;x<W;x++) {
            int a=bound(241-(x>190?(x-190)*12/10:x/7),0,245);
            for(int y=0;y<H;y++) {
                if(covered) blend(x,y,night?0x102447:0x455782,60);
                if(code==45 || code==48) blend(x,y,0xb6c8df,bound(150-abs(95-y)*2,0,150));
                blend(x,y,0x060e21,a);
            }
        }
    }
    void animate(uint32_t now,bool dark,int code,bool ripples=true) {
        // Deterministic particles keep their paths even when frame timing varies.
        unsigned seed=127;
        auto rnd=[&](int n){seed=1664525*seed+1013904223;return int((seed>>9)%n);};
        int phase=now/100;
        for(int k=0;k<19;k++) {
            int x=383+rnd(110),y=115+rnd(41);
            int a=ripples?50+int(43*sinf(phase*.20f+k*7)):0;
            for(int i=0;i<3+k%10;i++) blend(x+i,y,dark?ice:0xffddaa,a);
        }
        if(code>=1) {
            for(int k=0;k<(code==1?2:code==2?5:12);k++) {
                int x=175+(rnd(535)+int(now/(70+9*k)))%535;
                int y=10+rnd(code==45||code==48?93:46);
                int size=18+rnd(37);
                for(int i=-size;i<=size;i++) {
                    int h=int(size*(.16f+.055f*cosf(.19f*i+k))*(1.0f-float(i*i)/(size*size)));
                    for(int j=0;j<h;j++)
                        blend(x+i,y-j,dark?0x929ac6:0xffecea,bound(x+i-268,0,code<=2?90:55));
                }
            }
        } else if(dark) {
            for(int i=0;i<18;i++) {
                int x=316+rnd(320),y=3+rnd(40);
                int a=int(108+105*sinf(.24f*phase+i));
                blend(x,y,snow,a);blend(x-1,y,snow,a/2);blend(x+1,y,snow,a/2);
            }
        } else {
            for(int i=0;i<3;i++) {
                int x=675-int(now/62%440)+i*16, y=26+(i==1?-7:0)+int(2*sinf(.16f*phase+i));
                if(x<300) continue;
                int lift=int(3*cosf(.53f*phase+i));
                stroke(x-5,y-lift,x,y,0,0x242049);stroke(x,y,x+5,y-lift,0,0x242049);
            }
        }
        if(code<51) return;
        if(code>=95 && phase%120<4) {
            stroke(505,33,492,48,1,0xcac6ff);
            stroke(492,48,502,48,1,0xcac6ff);
            stroke(502,48,484,69,1,0xcac6ff);
        }
        bool snowy=(code>=71 && code<=77) || code==85 || code==86;
        for(int k=0;k<(code<60?40:100);++k) {
            int y=(rnd(180)+phase*(snowy?1+k%3:6+k%6))%180;
            int x=304+rnd(336)+(snowy?int(5*sinf(phase*.12f+k)):-y/5);
            if(snowy) disk(x,y,k%3==0?1:0,snow);
            else for(int j=0;j<4+k%5;j++) blend(x-j/4,y+j,0xc2e7ff,50+j*10);
        }
    }
};

struct Sample { int cpu,ram,gpu,temp,watts,vram; };
struct Weather {
    int temp,code,daylight,weekday,high,low;
    struct Forecast {int code,high,low;} next[3];
};
struct State {
    Weather wx={};
    Media media={};
    uint32_t titleStart=0;
    bool titleMoving=false;
    uint32_t volumeTime=0;
    int volumeDirection=0;
    uint32_t weatherTime=0;
    int page=0, count=0;
    Sample data[60]={};
    uint32_t lastData=0;
    bool clockSet=false;
    tm local={};
    void sample(uint32_t now,Sample s) {
        if(now-lastData>5000) count=0;
        if(count==60) {memmove(data,data+1,sizeof(Sample)*59); --count;}
        data[count++]=s;
        lastData=now;
    }
    bool live(uint32_t now) const {return count && now-lastData<=5000;}
    bool fresh(uint32_t now) const {return weatherTime && now-weatherTime<=1800000;}
    bool night(uint32_t now) const {
        return fresh(now)?!wx.daylight:(clockSet && (local.tm_hour<6 || local.tm_hour>=19));
    }
    void swipe(int dx) {
        if(abs(dx)<40) return;
        for(int i=0;i<pageCount;i++) if(page==pageOrder[i]) {
            page=pageOrder[(i+(dx<0?1:pageCount-1))%pageCount];
            break;
        }
    }
    static const char *condition(int code) {
        if(code<=1) return "CLEAR";
        if(code==2) return "PARTLY CLOUDY";
        if(code==3) return "OVERCAST";
        if(code<=48) return "FOG";
        if(code<60) return "DRIZZLE";
        if(code>=95) return "STORMS";
        if((code>=71 && code<=77) || code>=85) return "SNOW";
        if(code==66 || code==67) return "ICE";
        return "RAIN";
    }
    void symbol(Canvas c,int x,int y,int code,bool daylight,int scale) {
        int k=scale;
        if(code<=2) {
            int a=x-(code==2?10*k:0), b=y-(code==2?7*k:0);
            if(daylight) {
                for(int i=0;i<8;i++){
                    float t=0.785398f*i;
                    c.stroke(a+int(14*k*cosf(t)),b+int(14*k*sinf(t)),
                             a+int(18*k*cosf(t)),b+int(18*k*sinf(t)),k,amber);
                }
                c.disk(a,b,10*k,0xffd276);
            } else {
                c.disk(a,b,15*k,0xffe8ae); c.disk(a+6*k,b-5*k,13*k,ink);
            }
            if(code<2) return;
        }
        int cy=y+(code<=3?6:-2)*k;
        c.disk(x-11*k,cy,8*k,0xa3badb);c.disk(x+11*k,cy,8*k,0xa3badb);
        c.box(x-11*k,cy,22*k,8*k,0xa3badb);
        c.disk(x,cy-5*k,11*k,0xd8e8fa);
        c.disk(x+9*k,cy,7*k,0xd8e8fa);c.disk(x-9*k,cy,7*k,0xd8e8fa);
        c.box(x-9*k,cy,18*k,7*k,0xd8e8fa);
        if(code>3 && code<=48) {
            c.pill(x-16*k,cy+10*k,30*k,2*k,muted);c.pill(x-9*k,cy+15*k,25*k,2*k,muted);
        } else if(code>=95) {
            c.stroke(x+2*k,cy+7*k,x-4*k,cy+14*k,k,amber);
            c.box(x-4*k,cy+13*k,8*k,2*k,amber);
            c.stroke(x+4*k,cy+14*k,x-2*k,cy+21*k,k,amber);
        } else if(code>48) {
            for(int i=-1;i<=1;i++) {
                int a=x+i*10*k,b=cy+13*k;
                if((code>=71 && code<=77) || code>=85) c.disk(a,b+(i?0:k*4),k*2,snow);
                else c.stroke(a+k,b-k,a-k,b+k*4,k,ice);
            }
        }
    }
    void weather(Canvas c,uint32_t now) {
        c.printAt(25,29,small,"LOCAL WEATHER",ice,1);
        if(!weatherTime || now-weatherTime>=3600000) {
            c.printAt(25,88,label,"FORECAST UNAVAILABLE",snow);
            c.printAt(25,120,small,"CHECK THE PC APP AND INTERNET CONNECTION",muted);
            return;
        }
        char s[40];
        symbol(c,62,82,wx.code,wx.daylight,2);
        snprintf(s,sizeof s,"%d",wx.temp);
        int end=c.printAt(116,99,value,s,snow,-1);
        c.disk(end+7,76,4,snow);c.disk(end+7,76,2,ink);
        c.printAt(end+15,97,label,"F",snow);
        snprintf(s,sizeof s,"%s   %d / %d",condition(wx.code),wx.high,wx.low);
        c.printAt(24,140,small,s,snow);
        c.box(259,19,1,123,0x243756);
        const char *days[]={"SUN","MON","TUE","WED","THU","FRI","SAT"};
        for(int i=0;i<3;i++) {
            int x=325+i*119;
            c.center(x,31,small,days[(wx.weekday+i+1)%7],muted,2);
            auto d=wx.next[i];
            symbol(c,x,77,d.code,true,1);
            snprintf(s,sizeof s,"%d / %d",d.high,d.low);
            c.center(x,135,label,s,snow);
        }
        if(now-weatherTime>1800000) c.printAt(175,29,small,"STALE",amber);
        c.printAt(510,166,small,"OPEN-METEO",muted);
    }

    void metric(Canvas c,int x,const char* name,int n,const char* unit,RGB accent,int Sample::*field) {
        c.printAt(x,63,small,name,accent,1);
        char s[16];
        if(n<0) strcpy(s,"--"); else if(field==&Sample::vram) snprintf(s,sizeof s,"%d.%d",n/10,n%10);
        else snprintf(s,sizeof s,"%d",n);
        int end=c.printAt(x,108,value,s,snow,-1);
        if(field==&Sample::temp) {
            c.disk(end+7,94,3,muted); c.disk(end+7,94,1,ink); end+=7;
        }
        c.printAt(end+5,106,label,unit,muted);
        c.box(x,143,172,1,0x273650);
        int prev=0;
        for(int i=0;i<count;i++) {
            int v=data[i].*field;
            int scale=field==&Sample::watts?600:field==&Sample::vram?320:100;
            if(v<0) {prev=0;continue;}
            int y=142-bound(v*25/scale,0,25);
            int px=x+171-(count-1-i)*171/59;
            if(prev) c.stroke(x+171-(count-i)*171/59,prev,px,y,1,accent);
            c.disk(px,y,i==count-1?3:1,accent);
            prev=y;
        }
    }
    void skipButton(Canvas c,int direction,bool enabled) {
        int x=445+98*direction;
        for(int j=-27;j<=27;j++) for(int i=-27;i<=27;i++) {
            int d=i*i+j*j;
            if(d<=660) c.blend(x+i,66+j,0x040e28,201);
            else if(d<=767) {
                float r=sqrtf(d);
                if(r<27.5f) c.blend(x+i,66+j,0x040e28,int((r>26.5f?27.5f-r:1)*201));
                c.blend(x+i,66+j,snow,int(58*(1-fabsf(r-26.7f))));
            }
        }
        RGB color=enabled?snow:0x687694;
        c.box(x+9*direction-2,55,4,22,color);
        for(int i=-10;i<6;i++) {
            int h=10-(i+10)*10/16;
            c.box(x+direction*i,66-h,1,h*2+1,color);
        }
    }
    // A progress update from Link must not restart the title every 125 ms.
    bool updateMedia(const Media &next,uint32_t now) {
        bool changed=!media.fresh(now) || media.token!=next.token ||
                     strcmp(media.title,next.title) || strcmp(media.artist,next.artist);
        if(changed) titleStart=now;
        bool redraw=changed || media.flags!=next.flags;
        media=next;
        media.received=now;
        return redraw;
    }
    // Both scheduling and drawing use this clock. Never alternate between
    // one- and two-pixel jumps or restart the scroll at the end of a pass.
    uint32_t titleStep(uint32_t now) const {
        uint32_t elapsed=now-titleStart;
        return elapsed<=900?0:(elapsed-900)/33;
    }
    void drawTitle(Canvas c,uint32_t now,const char *title) {
        const int left=24,right=300;
        int width=c.width(track,title);
        titleMoving=width>right-left;
        if(!titleMoving) {
            c.printAt(left,69,track,title,snow);
            return;
        }
        // Round the gap to make the loop a whole number of two-pixel steps.
        int period=(width+49)&~1;
        int x=left-int((titleStep(now)*2)%period);
        c.printAt(x,69,track,title,snow,0,left,right);
        if(x+period<right) c.printAt(x+period,69,track,title,snow,0,left,right);
    }
    void mediaTime(Canvas c,unsigned sec,bool right) {
        char text[16];
        if(sec>=3600) snprintf(text,sizeof text,"%u:%02u:%02u",sec/3600,sec/60%60,sec%60);
        else snprintf(text,sizeof text,"%u:%02u",sec/60,sec%60);
        c.printAt(right?276-c.width(small,text):25,143,small,text,right?0xb2c8de:snow);
    }
    void mediaPage(Canvas c,uint32_t now) {
        bool connected=live(now) && media.fresh(now);
        bool active=connected && media.token;
        bool playing=active && media.has(Media::Playing);
        RGB accent=night(now)?mint:amber;
        c.animate(now,night(now),fresh(now)?wx.code:0,playing);
        for(int k=0;k<5;k++) {
            int h=playing?12+2*int(3*sinf((now%60000)*(.004f+.0007f*k)+k*2)):4;
            c.box(26+5*k,24-h/2,3,h,accent);
        }
        if(!active) {
            titleMoving=false;
            c.printAt(59,30,small,"MEDIA",accent,1);
            const char *headline="NO MEDIA",*hint="PLAY MUSIC ON YOUR PC";
            if(!live(now)) {headline="OFFLINE";hint="OPEN TINY HORIZON LINK";}
            else if(!connected) {headline="CONNECTING";hint="WAITING FOR LINK";}
            else if(media.has(Media::Unavailable)) {headline="UNAVAILABLE";hint="CHECK WINDOWS MEDIA";}
            c.printAt(24,78,track,headline,snow);
            c.printAt(25,112,small,hint,0xc4d3e8);
            return;
        }

        char suffix[40];
        if(media.total>1) snprintf(suffix,sizeof suffix,"  /  %s %u/%u",
            media.has(Media::Pinned)?"PINNED":"AUTO",media.index,media.total);
        else strcpy(suffix,playing?"  /  PLAYING":"  /  PAUSED");
        int x=c.fit(59,30,small,media.source,accent,230-c.width(small,suffix));
        c.printAt(x,30,small,suffix,accent);
        const char *title=*media.title?media.title:"UNTITLED";
        drawTitle(c,now,title);
        const Font &font=c.width(label,media.artist)<=276?label:small;
        c.fit(25,96,font,media.artist,0xc4d3e8,276);
        if(media.duration) {
            unsigned pos=media.position>media.duration?media.duration:media.position;
            int elapsed=249*pos/media.duration;
            c.box(26,115,249,3,0x475977);
            c.box(26,115,elapsed,3,accent);
            c.disk(26+elapsed,116,4,accent);
            mediaTime(c,pos,false);
            mediaTime(c,media.duration,true);
        }
        if(volumeDirection && now-volumeTime<900)
            c.center(150,143,small,volumeDirection>0?"VOLUME +":"VOLUME -",accent);
        else if(media.total>1) c.center(150,143,small,"TAP SOURCE",0xb2c8de);

        skipButton(c,-1,media.has(Media::CanPrevious));
        skipButton(c,1,media.has(Media::CanNext));
        RGB color=media.has(Media::CanToggle)?ink:0x8093a6;
        if(playing) {
            c.box(434,53,7,26,color); c.box(449,53,7,26,color);
        } else for(int i=-9;i<=12;i++) {
            int h=12-(i+9)*12/21;
            c.box(445+i,66-h,1,h*2+1,color);
        }
    }
    void paint(Canvas c,uint32_t now,const uint16_t *sky) {
        char s[64];
        bool online=live(now);
        if(page==4) {
            memcpy(c.buf,sky,W*H*2);
            mediaPage(c,now);
        } else if(page==0) {
            memcpy(c.buf,sky,W*H*2);
            c.animate(now,night(now),fresh(now)?wx.code:0);
            if(clockSet){
                const char *days[]={"SUNDAY","MONDAY","TUESDAY","WEDNESDAY","THURSDAY","FRIDAY","SATURDAY"};
                const char *months[]={"JAN","FEB","MAR","APR","MAY","JUN","JUL","AUG","SEP","OCT","NOV","DEC"};
                snprintf(s,sizeof s,"%s  /  %s %02d",days[local.tm_wday],months[local.tm_mon],local.tm_mday);
                c.printAt(26,34,small,s,0xffd395,1);
                snprintf(s,sizeof s,"%d:%02d",(local.tm_hour+11)%12+1,local.tm_min);
                int end=c.printAt(21,112,big,s,snow,-3);
                c.printAt(end+12,fresh(now)?71:109,label,local.tm_hour<12?"AM":"PM",snow);
                if(fresh(now)) {
                    snprintf(s,sizeof s,"%d",wx.temp);
                    int tx=c.printAt(end+12,108,label,s,0xffd395);
                    c.disk(tx+4,95,3,0xffd395); c.disk(tx+4,95,1,ink);
                    c.printAt(tx+9,108,label,"F",0xffd395);
                }
                c.box(27,132,end-27,3,0x435170);
                c.box(27,132,(local.tm_sec+1)*(end-27)/60,3,amber);
            } else {
                c.printAt(25,72,label,"TINY HORIZON",snow,3);
                c.printAt(25,104,small,"OPEN THE PC APP TO SYNC",amber);
            }
        } else {
            c.box(0,0,W,H,ink);
            if(page<3) {
                c.disk(28,24,4,online?mint:amber);
                c.printAt(43,30,small,page==1?"SYSTEM  /  OVERVIEW":"GRAPHICS  /  NVIDIA",snow,1);
                c.printAt(508,30,small,online?"LIVE   /   60 S":"OFFLINE",muted);
                if(!online) {
                    c.printAt(25,91,label,"WAITING FOR PC",amber);
                    c.printAt(25,122,small,"CONNECT USB AND OPEN TINY HORIZON LINK",muted);
                } else {
                    Sample a=data[count-1];
                    if(page==1) {
                        metric(c,25,"CPU",a.cpu,"%",mint,&Sample::cpu);
                        metric(c,234,"MEMORY",a.ram,"%",iris,&Sample::ram);
                        metric(c,442,"GPU",a.gpu,"%",ice,&Sample::gpu);
                    } else {
                        metric(c,25,"TEMP",a.temp,"C",amber,&Sample::temp);
                        metric(c,234,"POWER",a.watts,"W",mint,&Sample::watts);
                        metric(c,442,"VRAM",a.vram,"GB",iris,&Sample::vram);
                    }
                }
            } else {
                weather(c,now);
            }
        }
        for(int i=0;i<pageCount;i++){
            int x=W/2+(i-pageCount/2)*20;
            if(pageOrder[i]==page) c.pill(x-7,158,15,4,snow); else c.disk(x,160,2,0x71819b);
        }
    }
};
} // namespace horizon
