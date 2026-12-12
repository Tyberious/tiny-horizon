// Run via link_art.py. Render the firmware landscape at native pixel size.
#include "../Horizon/dashboard.h"
using namespace horizon;

int main() {
    static uint16_t frame[W*H];
    Canvas c{frame};
    c.landscape(false);
    c.animate(7200, false, 0);
    FILE* out = fopen("landscape.rgb", "wb");
    if (!out) return 1;
    // Frame the sun and its reflection, leaving room for the app title.
    for (int y=14; y<142; ++y) {
        for (int x=0; x<W; ++x) {
            RGB color = mixRGB(unpack(frame[y*W+x]), 0x0a1028, bound(350-x, 0, 104));
            fputc(color>>16, out);
            fputc(color>>8, out);
            fputc(color, out);
        }
    }
    return fclose(out) != 0;
}
