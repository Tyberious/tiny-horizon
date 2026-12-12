#pragma once
#include <stdint.h>
#include <stdlib.h>

namespace horizon {
struct Media {
    enum Flag : unsigned { Playing=1, CanToggle=2, CanPrevious=4, CanNext=8,
                           Pinned=16, Unavailable=32 };
    unsigned token,flags,position,duration,index,total;
    char source[21],title[97],artist[65];
    uint32_t received;
    bool fresh(uint32_t now) const {return received && now-received<3000;}
    bool has(unsigned flag) const {return (flags&flag)!=0;}
};

enum class Action { None, Back, Forward, Brightness, Source, Previous, Toggle, Next, Up, Down };
inline const char *mediaCommand(Action action) {
    switch(action) {
        case Action::Source: return "SOURCE";
        case Action::Previous: return "PREV";
        case Action::Toggle: return "TOGGLE";
        case Action::Next: return "NEXT";
        case Action::Up: return "UP";
        case Action::Down: return "DOWN";
        default: return "NONE";
    }
}

inline Action target(int x,int y,const Media &m) {
    if(m.total>1 && ((x<290 && y<50) || (x>=95 && x<=205 && y>=120 && y<160)))
        return Action::Source;
    if(abs(y-66)>44) return Action::None;
    if(abs(x-347)<=44 && m.has(Media::CanPrevious)) return Action::Previous;
    if(abs(x-445)<=44 && m.has(Media::CanToggle)) return Action::Toggle;
    if(abs(x-543)<=44 && m.has(Media::CanNext)) return Action::Next;
    return Action::None;
}

// Resolve on release, including movement between the first and last samples.
// A finger returning to its starting position must not trigger a button.
struct Gesture {
    int x,y,lastX,lastY,travel;
    uint32_t down;
    unsigned token;
    void begin(int a,int b,uint32_t now,unsigned session) {
        x=lastX=a; y=lastY=b; down=now; token=session; travel=0;
    }
    void move(int a,int b) {
        lastX=a;lastY=b;
        if(abs(a-x)>travel) travel=abs(a-x);
        if(abs(b-y)>travel) travel=abs(b-y);
    }
    Action release(uint32_t now,bool onMedia,const Media &m) const {
        int dx=lastX-x,dy=lastY-y;
        if(abs(dx)>=40 && abs(dx)>abs(dy)) return dx<0?Action::Forward:Action::Back;
        if(now-down>650 && travel<32) return Action::Brightness;
        if(!onMedia || !token || token!=m.token || !m.fresh(now)) return Action::None;
        if(abs(dy)>=32 && abs(dy)>abs(dx)) return dy<0?Action::Up:Action::Down;
        if(now-down>500 || travel>18) return Action::None;
        Action start=target(x,y,m);
        return start==target(lastX,lastY,m)?start:Action::None;
    }
};

// Consume each gesture once, never replaying it after a timeout or source change.
struct PendingAction {
    unsigned token=0;
    uint32_t queued=0;
    Action action=Action::None;
    void put(Action a,unsigned session,uint32_t now) {
        action=a;token=session;queued=now;
    }
    Action take(unsigned session,uint32_t now) {
        Action result=token && token==session && now-queued<900?action:Action::None;
        action=Action::None;
        return result;
    }
};
}
