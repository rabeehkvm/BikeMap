#pragma once
#define LGFX_USE_V1
#include <LovyanGFX.hpp>

// Wiring. The 7-pin display has no backlight pin.
constexpr int PIN_SCL = 4, PIN_SDA = 6, PIN_DC = 5, PIN_CS = 7, PIN_RST = 10;
constexpr int PIN_BUTTON = 9; // the board's own BOOT button

class Display : public lgfx::LGFX_Device {
    lgfx::Bus_SPI bus;
    lgfx::Panel_GC9A01 panel;

public:
    Display() {
        auto b = bus.config();
        b.spi_host = SPI2_HOST;
        b.spi_mode = 0;
        b.freq_write = 40000000; // lower to 20000000 if the picture shows noise
        b.spi_3wire = true;
        b.dma_channel = SPI_DMA_CH_AUTO;
        b.pin_sclk = PIN_SCL;
        b.pin_mosi = PIN_SDA;
        b.pin_miso = -1;
        b.pin_dc = PIN_DC;
        bus.config(b);
        panel.setBus(&bus);

        auto p = panel.config();
        p.pin_cs = PIN_CS;
        p.pin_rst = PIN_RST;
        p.pin_busy = -1;
        p.panel_width = p.memory_width = 240;
        p.panel_height = p.memory_height = 240;
        p.readable = false;
        p.invert = true;     // if colours look like a photo negative, set false
        p.rgb_order = false; // if red and blue are swapped, set true
        p.bus_shared = false;
        panel.config(p);
        setPanel(&panel);
    }
};
