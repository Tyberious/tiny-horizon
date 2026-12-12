// Waveshare ESP32-S3-Touch-LCD-3.49 Rev1.1 (V2) only.
// QSPI commands and touch mapping follow Waveshare's 09_LVGL_V8_Test.
#include <Arduino.h>
#include <Wire.h>
#include <driver/spi_master.h>
#include <esp_lcd_io_spi.h>
#include <esp_lcd_panel_io.h>
#include <sys/time.h>
#include "protocol.h"
#include "card.h"

using namespace horizon;
static State ui;
static PendingAction pending;
static uint16_t *frame, *sky, *stripe;
static esp_lcd_panel_io_handle_t lcd;
static SemaphoreHandle_t done;
static bool dirty=true;
static int scene=-1;
static uint32_t taps=0, frames=0, touchReads=0;
static int brightness=0;
static const int levels[]={0,90,185};
static uint8_t lastReport[6];
static uint32_t presses=0;

// This factory revision uses an inverted GPIO42. Keep full brightness DC.
void applyLight() {
    if(brightness==0) {
        ledcDetach(42);
        pinMode(42,OUTPUT); digitalWrite(42,LOW);
    } else {
        if(brightness==1) ledcAttach(42,50000,8);
        ledcWrite(42,levels[brightness]);
    }
}

bool writeReg(uint8_t addr,uint8_t reg,uint8_t data) {
    Wire.beginTransmission(addr);
    Wire.write(reg); Wire.write(data);
    return Wire.endTransmission()==0;
}

bool readRegs(uint8_t addr,uint8_t reg,uint8_t *data,size_t n) {
    Wire.beginTransmission(addr); Wire.write(reg);
    if(Wire.endTransmission(false) || Wire.requestFrom(addr,n)!=n) return false;
    return Wire.readBytes(data,n)==n;
}

int decimalBCD(uint8_t v) {return (v>>4)*10+(v&15);}
uint8_t bcd(int v) {return (v/10)*16+v%10;}

// Local wall time, deliberately represented with no timezone conversion on the board.
time_t rtcTime() {
    uint8_t a[7],ctl;
    if(!readRegs(0x51,0,&ctl,1) || (ctl&0x22) ||
       !readRegs(0x51,4,a,7) || (a[0]&128)) return 0;
    tm t={};
    t.tm_sec=decimalBCD(a[0]); t.tm_min=decimalBCD(a[1]&127);
    t.tm_hour=decimalBCD(a[2]&63); t.tm_mday=decimalBCD(a[3]&63);
    t.tm_mon=decimalBCD(a[5]&31)-1; t.tm_year=decimalBCD(a[6])+100;
    return mktime(&t);
}

bool syncRTC(time_t now) {
    tm t; gmtime_r(&now,&t);
    uint8_t ctl;
    if(!readRegs(0x51,0,&ctl,1) || !writeReg(0x51,0,ctl&~0x22)) return false;
    uint8_t data[]={4,bcd(t.tm_sec),bcd(t.tm_min),bcd(t.tm_hour),bcd(t.tm_mday),
        uint8_t(t.tm_wday),bcd(t.tm_mon+1),bcd(t.tm_year-100)};
    Wire.beginTransmission(0x51);
    Wire.write(data,sizeof data);
    return Wire.endTransmission()==0;
}

void setClock(time_t local) {
    timeval tv={local,0}; settimeofday(&tv,nullptr);
    ui.clockSet=true;
}

bool IRAM_ATTR flushed(esp_lcd_panel_io_handle_t,esp_lcd_panel_io_event_data_t*,void*) {
    BaseType_t woken=pdFALSE;
    xSemaphoreGiveFromISR(done,&woken);
    return woken==pdTRUE;
}

void command(int reg,const uint8_t *data=nullptr,size_t n=0) {
    ESP_ERROR_CHECK(esp_lcd_panel_io_tx_param(lcd,0x02000000|(reg<<8),data,n));
}

bool initPanel() {
    pinMode(42,OUTPUT); digitalWrite(42,LOW);
    // P1 backlight enable, P5 LCD reset, P6 system power hold.
    if(!writeReg(0x20,1,0xfd) || !writeReg(0x20,3,0x9d)) return false;
    spi_bus_config_t bus={};
    bus.data0_io_num=11; bus.data1_io_num=12; bus.data2_io_num=13; bus.data3_io_num=14;
    bus.sclk_io_num=10; bus.max_transfer_sz=H*64*2;
    ESP_ERROR_CHECK(spi_bus_initialize(SPI3_HOST,&bus,SPI_DMA_CH_AUTO));
    esp_lcd_panel_io_spi_config_t cfg={};
    cfg.cs_gpio_num=9; cfg.dc_gpio_num=-1; cfg.spi_mode=3;
    cfg.pclk_hz=40000000; cfg.trans_queue_depth=2;
    cfg.on_color_trans_done=flushed; cfg.lcd_cmd_bits=32; cfg.lcd_param_bits=8;
    cfg.flags.quad_mode=true;
    ESP_ERROR_CHECK(esp_lcd_new_panel_io_spi(SPI3_HOST,&cfg,&lcd));
    delay(30); if(!writeReg(0x20,1,0xdd)) return false;
    delay(250); if(!writeReg(0x20,1,0xfd)) return false;
    delay(30);
    const uint8_t rgb=0, depth=0x55;
    command(0x11); delay(100);
    command(0x36,&rgb,1); command(0x3a,&depth,1);
    command(0x11); delay(100); command(0x29); delay(100);
    return true;
}

void flushPanel() {
    const uint8_t columns[]={0,0,0,H-1};
    for(int x=0;x<W;x+=64) {
        // Read contiguous spans from PSRAM. The rotated writes stay in fast internal RAM.
        for(int j=H-1;j>=0;--j) {
            const uint16_t *row=frame+j*W+x;
            for(int i=0;i<64;++i) stripe[i*H+H-1-j]=__builtin_bswap16(row[i]);
        }
        command(0x2a,columns,4);
        ESP_ERROR_CHECK(esp_lcd_panel_io_tx_color(lcd,x?0x32003c00:0x32002c00,stripe,H*64*2));
        if(xSemaphoreTake(done,pdMS_TO_TICKS(500))!=pdTRUE) ESP.restart();
    }
    frames++;
}

void paint(uint32_t now) {
    time_t wall=time(nullptr);
    gmtime_r(&wall,&ui.local);
    bool night=ui.night(now);
    int code=ui.fresh(now)?ui.wx.code:0;
    bool media=ui.page==4;
    int key=code+100*int(night)+200*int(media);
    if(scene!=key) {Canvas{sky}.landscape(night,code,media);scene=key;}
    ui.paint(Canvas{frame},now,sky);
    flushPanel();
    dirty=false;
}

void navigate(int dx) {
    ui.swipe(dx);
    pending.action=Action::None;
    ui.media={};ui.titleMoving=false;ui.volumeDirection=0;
    dirty=true;
}

void touch(uint32_t now) {
    static uint32_t last=0;
    static Gesture gesture;
    static bool tracking=false;
    static int up=0;
    if(now-last<12) return;
    last=now;
    const uint8_t cmd[]={0xb5,0xab,0xa5,0x5a,0,0,0,0x0e,0,0,0};
    uint8_t a[32];
    Wire1.beginTransmission(0x3b); Wire1.write(cmd,sizeof cmd);
    if(Wire1.endTransmission(false) || Wire1.requestFrom(0x3b,32)!=32 ||
        Wire1.readBytes(a,32)!=32) return;
    touchReads++;
    memcpy(lastReport,a,6);
    // Idle reads on this unit are all 0x02, which is not a two-finger press.
    int rawX=((a[2]&15)<<8)|a[3], rawY=((a[4]&15)<<8)|a[5];
    if(a[0]==0 && a[1]==1 && rawX<=640 && rawY<=172 && (a[2]>>6)!=1) {
        presses++;
        int x=bound(639-rawX,0,639),y=bound(171-rawY,0,171);
        if(!tracking) {
            gesture.begin(x,y,now,ui.media.fresh(now)?ui.media.token:0);
            tracking=true;
        }
        gesture.move(x,y);up=0;
    } else if(tracking && ++up>=2) {
        Action a=gesture.release(now,ui.page==4 && ui.live(now),ui.media);
        if(a==Action::Brightness) {
            brightness=(brightness+1)%3;
            applyLight();
        } else if(a==Action::Forward || a==Action::Back) {
            navigate(a==Action::Forward?-60:60);
        } else if(a!=Action::None) {
            pending.put(a,ui.media.token,now);
        }
        taps++;dirty=true;tracking=false;
    }
}

void serialInput(uint32_t now) {
    static char line[256];
    static size_t n=0;
    static bool invalid=false;
    static uint32_t lastRTC=0;
    while(Serial.available()) {
        int ch=Serial.read();
        if(ch=='\r') continue;
        if(ch!='\n') {
            if(ch<32 || ch>126 || n>=sizeof(line)-1) invalid=true;
            else line[n++]=ch;
            continue;
        }
        line[n]=0; n=0;
        if(invalid) {invalid=false;continue;}
        if(!strncmp(line,"MD1 ",4)) {
            Media next={};unsigned poll;
            if(!parseMedia(line,poll,next)) continue;
            Action a=pending.take(next.token,now);
            if(ui.page!=4 || !ui.live(now)) a=Action::None;
            else {
                if(!ui.media.fresh(now)) a=Action::None;
                if(ui.updateMedia(next,now)) dirty=true;
                if(a==Action::Up || a==Action::Down) {
                    ui.volumeDirection=a==Action::Up?1:-1;
                    ui.volumeTime=now;
                    dirty=true;
                }
            }
            char reply[48];
            snprintf(reply,sizeof reply,"MDOK %u %u %s",poll,next.token,mediaCommand(a));
            Serial.printf("%s*%04X\n",reply,crc16(reply));
            continue;
        }
        if(!strncmp(line,"WX1 ",4)) {
            Weather w;
            if(parseWeather(line,w)) {
                ui.wx=w;ui.weatherTime=now;dirty=true;
                Serial.printf("WXOK %d %d\n",w.temp,w.code);
            }
            continue;
        }
        if(!strcmp(line,"SD?")) {card::scan();continue;}
        if(!strcmp(line,"TOUCH?")) {
            uint8_t inputs=0;
            readRegs(0x20,0,&inputs,1);
            Serial.printf("TOUCH %02x %02x %02x %02x %02x %02x hits=%lu exio=%02x level=%d\n",
                lastReport[0],lastReport[1],lastReport[2],lastReport[3],lastReport[4],lastReport[5],
                presses,inputs,brightness);
            continue;
        }
        if(!strcmp(line,"HORIZON?")) {
            Serial.printf("HORIZON/1 page=%d frames=%lu touch=%lu taps=%lu rtc=%lld live=%d media=1\n",
                ui.page,frames,touchReads,taps,(long long)rtcTime(),ui.live(now));
            continue;
        }
        unsigned seq,epoch; Sample s;
        if(!parse(line,seq,epoch,s)) continue;
        bool adjust=!ui.clockSet || llabs(time(nullptr)-(time_t)epoch)>1;
        if(adjust) setClock(epoch);
        if(adjust || !lastRTC || now-lastRTC>3600000) {
            if(syncRTC(epoch)) lastRTC=now;
        }
        ui.sample(now,s);
        if(ui.page==1 || ui.page==2 || adjust) dirty=true;
        // Old versions of Link index a four-element array with this field.
        if(ui.page==4) Serial.printf("OK %u 0 MEDIA\n",seq);
        else Serial.printf("OK %u %d\n",seq,ui.page);
    }
}

void setup() {
    Serial.begin(115200);
    Wire.begin(47,48,300000); Wire1.begin(17,18,300000);
    Wire.setTimeOut(25); Wire1.setTimeOut(25);
    done=xSemaphoreCreateBinary();
    frame=(uint16_t*)ps_malloc(W*H*2); sky=(uint16_t*)ps_malloc(W*H*2);
    stripe=(uint16_t*)heap_caps_malloc(H*64*2,MALLOC_CAP_DMA|MALLOC_CAP_INTERNAL);
    if(!frame || !stripe || !sky || !done || !initPanel()) {
        while(true) {Serial.println("HORIZON ERROR: check V2 expander and PSRAM");delay(1000);}
    }
    time_t rtc=rtcTime();
    if(rtc>=1704067200 && rtc<4102444800LL) setClock(rtc);
    paint(millis());
    pinMode(0,INPUT_PULLUP);
    if(!writeReg(0x20,1,0xff))
        Serial.println("HORIZON ERROR: backlight");
}

void loop() {
    static time_t prev=-1;
    static uint32_t lastFrame=0;
    static bool online=false;
    uint32_t now=millis();
    static uint32_t lastKey=0;
    static bool held=false;
    if(!digitalRead(0)) {
        if(!held && now-lastKey>220) {navigate(-60);lastKey=now;}
        held=true;
    } else held=false;
    touch(now);serialInput(now);
    time_t wall=time(nullptr);
    if(ui.weatherTime && now-ui.weatherTime>=3600000) ui.weatherTime=0;
    bool scrolling=ui.page==4 && ui.titleMoving && ui.titleStep(now)>0;
    if((prev!=wall && !scrolling) || online!=ui.live(now)) dirty=true;
    prev=wall;online=ui.live(now);
    uint32_t interval=ui.fresh(now) && ui.wx.code>=51?100:180;
    if(scrolling) {
        if(ui.titleStep(now)!=ui.titleStep(lastFrame)) dirty=true;
    } else if((ui.page==0 || ui.page==4) && now-lastFrame>=interval) dirty=true;
    if(dirty) {paint(now);lastFrame=now;}
    delay(scrolling?1:3);
}
