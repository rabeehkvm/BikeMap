// PC test: checks the message reader and saves every screen as a picture.
#include "../src/Screen.h"
#include <cstring>
#include <iostream>
#include <vector>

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

    Alert a;
    bool hello;
    auto alert = [&](const std::string& t) { return parseAlert(t.data(), t.size(), a, hello); };
    check("Android message", alert(R"({"k":"msg","n":"Rashid മലപ്പുറം","a":"WhatsApp"})") && a.kind == AlertKind::Message && !strcmp(a.name, "Rashid") && !strcmp(a.app, "WhatsApp") && !hello);
    check("Android call and end", alert(R"({"k":"call","n":"Amma"})") && a.kind == AlertKind::Call && alert(R"({"k":"end"})") && a.kind == AlertKind::End);
    check("iPhone hello", alert(R"({"k":"ios"})") && hello && a.kind == AlertKind::None);
    check("a turn is not an alert", !alert(R"({"t":"left","m":5})") && !alert(R"({"k":"other"})") && !alert("{"));
    check("long name is cut", alert("{\"k\":\"call\",\"n\":\"" + std::string(150, 'x') + "\"}") && strlen(a.name) == 47);

    uint32_t id = 0;
    const uint8_t call[] = {0, 0x18, 1, 1, 0x78, 0x56, 0x34, 0xF2}, old[] = {0, 4, 4, 1, 1, 0, 0, 0}, gone[] = {2, 0, 1, 0, 0x78, 0x56, 0x34, 0xF2}, news[] = {0, 0, 7, 1, 1, 0, 0, 0};
    check("iPhone call event", ancs::readEvent(call, 8, id) == AlertKind::Call && id == 0xF2345678u);
    check("iPhone event filter", ancs::readEvent(old, 8, id) == AlertKind::None && ancs::readEvent(news, 8, id) == AlertKind::None && ancs::readEvent(call, 7, id) == AlertKind::None);
    check("iPhone call ended", ancs::readEvent(gone, 8, id) == AlertKind::End && id == 0xF2345678u);
    uint8_t request[ancs::REQUEST_SIZE];
    ancs::makeRequest(0xF2345678u, request);
    const uint8_t expected[] = {0, 0x78, 0x56, 0x34, 0xF2, 0, 1, 47, 0};
    check("iPhone request bytes", !memcmp(request, expected, sizeof expected));

    std::string answer("\0\x78\x56\x34\xF2\0\x15\0net.whatsapp.WhatsApp\1\6\0Rashid", 5 + 3 + 21 + 3 + 6);
    auto bytes = reinterpret_cast<const uint8_t*>(answer.data());
    bool everyCut = true;
    for (size_t cut = 1; cut < answer.size(); cut++) { // the answer may be split anywhere
        ancs::Reply reply;
        Alert r;
        everyCut &= !reply.add(bytes, cut, 0xF2345678u, r) && reply.add(bytes + cut, answer.size() - cut, 0xF2345678u, r) && !strcmp(r.name, "Rashid") && !strcmp(r.app, "WhatsApp");
    }
    check("iPhone answer in two pieces, every split", everyCut);
    ancs::Reply reply;
    Alert r;
    check("answer for another id is refused", !reply.add(bytes, answer.size(), 5, r));
    check("too long answer does not overflow", !reply.add(std::vector<uint8_t>(300).data(), 300, 0, r) && reply.add(bytes, answer.size(), 0xF2345678u, r));
    check("unknown app id", ancs::appName("com.example.chat") == "chat" && ancs::appName("x") == "x");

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
    auto make = [](AlertKind k, const char* name, const char* app) { Alert x; x.kind = k; setText(x, name, app); return x; };
    n.metres = 1240;
    drawAlert(s, make(AlertKind::Call, "Rashid", ""), &n);
    save("call");
    drawAlert(s, make(AlertKind::Message, "Muhammed Shafi Kondotty Family Group", "WhatsApp"), &n);
    save("message");
    drawAlert(s, make(AlertKind::MissedCall, "+91 98765 43210", ""), nullptr);
    save("missed-call");
    drawAlert(s, make(AlertKind::Reminder, "Team meeting", "Calendar"), nullptr);
    save("reminder");
    const auto near = make(AlertKind::Call, "Rashid", "");
    n.metres = 120;
    drawNav(s, n, false, &near);
    save("call-near-turn");
    drawStatus(s, "BikeMap", "Open the app and tap", "Connect bike");
    save("waiting");
    std::cout << (failed ? "Failed\n" : "All passed\n");
    return failed;
}
