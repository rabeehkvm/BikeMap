// PC test: checks the message reader and saves every screen as a picture.
#include "../src/Screen.h"
#include <cstring>
#include <iostream>

static int failed = 0;
static void check(const std::string& name, bool ok) {
    std::cout << (ok ? "ok    " : "FAIL  ") << name << "\n";
    failed += !ok;
}

int main() {
    NavMessage m;
    auto parse = [&](const std::string& t) { m = {}; return parseNav(t.data(), t.size(), m); };
    check("full message", parse("{\"t\":\"roundabout\",\"m\":474,\"r\":\"Calicut Highway\",\"d\":3867,\"e\":5,\"x\":2,\"b\":306}\n") &&
        m.turn == "roundabout" && m.metres == 474 && m.road == "Calicut Highway" && m.remaining == 3867 && m.minutes == 5 && m.exit == 2);
    check("no exit", parse(R"({"t":"left","m":5,"r":"","d":1,"e":1})") && m.exit == 0);
    check("Malayalam words dropped, road number kept", parse("{\"t\":\"left\",\"r\":\"മലപ്പുറം റോഡ് NH966\"}") && m.road == "NH966");
    check("broken messages refused", !parse("{\"t\":\"left\",\"m\":") && !parse("hello") && !parse("[]") && !parse("{\"m\":5}") && !parse(""));
    check("distances", distanceText(1250) == "1.2 km" && distanceText(346) == "350 m" && distanceText(-5) == "0 m");

    LGFX_Sprite s;
    s.setColorDepth(8);
    check("canvas", s.createSprite(240, 240) != nullptr);
    auto save = [&](const std::string& name) {
        // Nothing may be drawn outside the round glass
        int outside = 0;
        for (int y = 0; y < 240; y++) for (int x = 0; x < 240; x++)
            if ((x - 119.5) * (x - 119.5) + (y - 119.5) * (y - 119.5) > 120 * 120 && s.readPixel(x, y) != 0) outside++;
        check(name + " stays inside the circle", outside == 0);
        size_t n;
        void* png = s.createPng(&n, 0, 0, 240, 240);
        FILE* f = fopen((name + ".png").c_str(), "wb");
        fwrite(png, 1, n, f);
        fclose(f);
        free(png);
    };
    for (const char* t : {"straight", "left", "right", "slight-left", "slight-right", "sharp-left", "sharp-right", "uturn", "roundabout", "arrive", "off-route"}) {
        NavMessage n;
        n.turn = t; n.metres = strcmp(t, "arrive") ? 180 : 0; n.road = strcmp(t, "arrive") ? "Calicut-Malappuram-Palakkad Highway NH966" : "Destination";
        n.remaining = 3900; n.minutes = 5; n.exit = 2;
        drawNav(s, n, false);
        save(t);
    }
    NavMessage n;
    n.turn = "left"; n.metres = 1240; n.road = "Tirur - Malappuram - Manjeri Road";
    drawNav(s, n, false);
    save("long-road");
    drawNav(s, n, true);
    save("stale");
    drawStatus(s, "BikeMap", "Open the app and tap", "Connect bike");
    save("waiting");
    std::cout << (failed ? "Failed\n" : "All passed\n");
    return failed;
}
