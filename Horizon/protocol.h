#pragma once
#include "dashboard.h"
namespace horizon {
inline uint16_t crc16(const char *s) {
    uint16_t crc=0xffff;
    while(*s) {
        crc ^= uint8_t(*s++)<<8;
        for(int i=0;i<8;i++) crc=(crc&0x8000)?(crc<<1)^0x1021:crc<<1;
    }
    return crc;
}
inline bool validCRC(char *line) {
    char *star=strchr(line,'*');
    unsigned crc;
    if(!star || strlen(star+1)!=4 || sscanf(star+1,"%4x",&crc)!=1) return false;
    *star=0;
    return crc16(line)==crc;
}
inline bool parseWeather(char *line,Weather &w) {
    if(!validCRC(line)) return false;
    int used=0;
    if(sscanf(line,"WX1 %d %d %d %d %d %d %d %d %d %d %d %d %d %d %d%n",
        &w.temp,&w.code,&w.daylight,&w.weekday,&w.high,&w.low,
        &w.next[0].code,&w.next[0].high,&w.next[0].low,
        &w.next[1].code,&w.next[1].high,&w.next[1].low,
        &w.next[2].code,&w.next[2].high,&w.next[2].low,&used)!=15 || line[used]) return false;
    for(auto d:w.next) if(d.code<0 || d.code>99 || d.low< -99 || d.high>150 || d.low>d.high) return false;
    return w.weekday>=0 && w.weekday<=6 && (w.daylight==0 || w.daylight==1) &&
        w.temp>=-99 && w.temp<=150 && w.code>=0 && w.code<=99 &&
        w.low>=-99 && w.high<=150 && w.low<=w.high;
}
inline bool parse(char *line, unsigned &seq, unsigned &epoch, Sample &s) {
    if(!validCRC(line)) return false;
    int used=0;
    if(sscanf(line,"HZ1 %u %u %d %d %d %d %d %d%n",&seq,&epoch,&s.cpu,&s.ram,
        &s.gpu,&s.temp,&s.watts,&s.vram,&used)!=8 || line[used]) return false;
    return epoch>=1704067200U && epoch<4102444800U && s.cpu>=-1 && s.cpu<=100 &&
        s.ram>=-1 && s.ram<=100 && s.gpu>=-1 && s.gpu<=100 && s.temp>=-1 &&
        s.temp<=150 && s.watts>=-1 && s.watts<=2000 && s.vram>=-1 && s.vram<=999;
}
}
