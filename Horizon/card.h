#pragma once
#include "driver/sdmmc_host.h"
#include "sdmmc_cmd.h"

// One-shot SD? diagnostic. No filesystem mount or write path.
// Only count root directory entries. Never traverse into files or subfolders.
namespace card {
static uint32_t le32(const uint8_t *p) {
    return p[0]|uint32_t(p[1])<<8|uint32_t(p[2])<<16|uint32_t(p[3])<<24;
}
static void inspect(sdmmc_card_t &sd) {
    alignas(4) uint8_t sector[512];
    const uint32_t limit=sd.csd.capacity;
    Serial.printf("SD sectors=%lu bytes_per_sector=%d\n",limit,sd.csd.sector_size);
    auto read=[&](uint64_t lba) {
        return lba<limit && sdmmc_read_sectors(&sd,sector,lba,1)==ESP_OK;
    };
    if(sd.csd.sector_size!=512 || !read(0)) return;
    uint32_t base=0;
    if(memcmp(sector+3,"EXFAT   ",8) && memcmp(sector+82,"FAT32   ",8)) {
        if(sector[510]!=0x55 || sector[511]!=0xaa) return;
        base=le32(sector+454);
        if(!base || !read(base)) return;
    }
    bool ex=!memcmp(sector+3,"EXFAT   ",8);
    if(!ex && memcmp(sector+82,"FAT32   ",8)) return;
    if(ex?(sector[108]!=9 || sector[109]>16):(sector[11]!=0 || sector[12]!=2)) return;
    uint32_t spc=ex?(1U<<sector[109]):sector[13];
    uint64_t fat=uint64_t(base)+(ex?le32(sector+80):(sector[14]+256*sector[15]));
    uint64_t heap=ex?uint64_t(base)+le32(sector+88):fat+uint64_t(sector[16])*le32(sector+36);
    uint32_t cluster=le32(sector+(ex?96:44));
    if(!spc || (spc&(spc-1)) || fat<=base || heap<=fat || heap>=limit) return;
    int files=0, dirs=0, hidden=0;
    bool complete=false;
    uint32_t start=millis();
    while(cluster>=2 && cluster<0x0ffffff8 && !complete) {
        uint64_t first=heap+uint64_t(cluster-2)*spc;
        for(uint32_t i=0;i<spc && !complete;++i) {
            if(millis()-start>2500 || !read(first+i)) return;
            for(int j=0;j<512;j+=32) {
                uint8_t *entry=sector+j;
                if(!entry[0]) {complete=true;break;}
                if(ex?entry[0]!=0x85:(entry[0]==0xe5 || (entry[11]&8))) continue;
                uint8_t attr=entry[ex?4:11];
                if(attr&16) dirs++; else files++;
                if(attr&6) hidden++;
            }
        }
        if(!complete) {
            if(fat+cluster/128>=heap || !read(fat+cluster/128)) return;
            cluster=le32(sector+(cluster%128)*4);
            if(!ex) cluster&=0x0fffffff;
            complete=cluster>=(ex?0xfffffff8:0x0ffffff8);
        }
    }
    if(complete) Serial.printf("SD %s base=%lu root_files=%d root_dirs=%d hidden_or_system=%d\n",
        ex?"exFAT":"FAT32",base,files,dirs,hidden);
}
static void scan() {
    sdmmc_host_t host=SDMMC_HOST_DEFAULT();
    host.max_freq_khz=SDMMC_FREQ_DEFAULT;
    sdmmc_slot_config_t config=SDMMC_SLOT_CONFIG_DEFAULT();
    config.width=1; config.clk=GPIO_NUM_41; config.cmd=GPIO_NUM_39; config.d0=GPIO_NUM_40;
    sdmmc_card_t sd={};
    esp_err_t err=sdmmc_host_init();
    if(err==ESP_OK) {
        err=sdmmc_host_init_slot(host.slot,&config);
        if(err==ESP_OK) err=sdmmc_card_init(&host,&sd);
        if(err==ESP_OK) inspect(sd);
        sdmmc_host_deinit();
    }
    Serial.printf("SD end %s\n",esp_err_to_name(err));
}
}
