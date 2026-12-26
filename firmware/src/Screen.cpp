#include "Screen.h"
#include <algorithm>
#include <cctype>
#include <cstdio>
#include <cstring>

namespace {
constexpr uint32_t BLACK = 0x000000u, WHITE = 0xFFFFFFu, CYAN = 0x00D8F5u, GREY = 0xB6B6AAu, DIM = 0x242455u, AMBER = 0xFFC24Au, GREEN = 0x5FE08Au, RED = 0xFF5A4Au;

struct Point { int8_t x, y; };
struct Icon { const char* name; Point line[4]; int lineCount; Point head[3]; };

// On a 48 x 48 grid, the same shapes as the phone app
const Icon ICONS[] = {
    {"straight", {{24, 43}, {24, 7}}, 2, {{11, 20}, {24, 7}, {37, 20}}},
    {"left", {{36, 43}, {36, 20}, {9, 20}}, 3, {{20, 9}, {9, 20}, {20, 31}}},
    {"right", {{12, 43}, {12, 20}, {39, 20}}, 3, {{28, 9}, {39, 20}, {28, 31}}},
    {"slight-left", {{31, 43}, {31, 27}, {13, 9}}, 3, {{13, 25}, {13, 9}, {29, 9}}},
    {"slight-right", {{17, 43}, {17, 27}, {35, 9}}, 3, {{19, 9}, {35, 9}, {35, 25}}},
    {"sharp-left", {{35, 43}, {35, 9}, {12, 33}}, 3, {{12, 17}, {12, 33}, {28, 33}}},
    {"sharp-right", {{13, 43}, {13, 9}, {36, 33}}, 3, {{20, 33}, {36, 33}, {36, 17}}},
};

constexpr int ROW1 = 188, ROW2 = 158; // text widths that fit inside the ring
constexpr float SCALE = 2.0f;
constexpr int LEFT = 72, TOP = 26;
int px(float x) { return LEFT + static_cast<int>(x * SCALE); }
int py(float y) { return TOP + static_cast<int>(y * SCALE); }

void stroke(LGFX_Sprite& s, const Point* p, int n, uint32_t c) {
    for (int i = 1; i < n; i++) s.drawWideLine(px(p[i - 1].x), py(p[i - 1].y), px(p[i].x), py(p[i].y), 5.5f, c);
}

void drawIcon(LGFX_Sprite& s, const NavMessage& m, uint32_t c) {
    if (m.turn == "roundabout") {
        const Point stem[] = {{24, 43}, {24, 38}}, out[] = {{33, 15}, {41, 7}}, head[] = {{30, 7}, {41, 7}, {41, 18}};
        s.fillArc(px(24), py(25), 21, 31, 0, 360, c);
        stroke(s, stem, 2, c);
        stroke(s, out, 2, c);
        stroke(s, head, 3, c);
        if (m.exit > 0) {
            char n[8];
            snprintf(n, sizeof n, "%d", m.exit);
            s.setFont(&fonts::FreeSansBold18pt7b);
            s.setTextColor(WHITE);
            s.drawString(n, px(24), py(25));
        }
    } else if (m.turn == "uturn") {
        const Point right[] = {{35, 43}, {35, 18}}, left[] = {{13, 18}, {13, 35}}, head[] = {{3, 25}, {13, 35}, {23, 25}};
        s.fillArc(px(24), py(18), 17, 27, 180, 360, c);
        stroke(s, right, 2, c);
        stroke(s, left, 2, c);
        stroke(s, head, 3, c);
    } else if (m.turn == "arrive") {
        const Point pole[] = {{13, 44}, {13, 7}};
        stroke(s, pole, 2, c);
        s.fillTriangle(px(14), py(6), px(41), py(16), px(14), py(27), c);
    } else if (m.turn == "off-route") {
        // The phone sends a compass bearing but not which way the bike points,
        // so an arrow here could point the wrong way.
        const Point mark[] = {{24, 19}, {24, 29}};
        s.fillTriangle(px(24), py(4), px(2), py(43), px(46), py(43), c);
        s.drawWideLine(px(mark[0].x), py(mark[0].y), px(mark[1].x), py(mark[1].y), 4, BLACK);
        s.fillSmoothCircle(px(24), py(37), 4, BLACK);
    } else {
        const Icon* icon = &ICONS[0];
        for (auto& i : ICONS) if (m.turn == i.name) icon = &i;
        stroke(s, icon->line, icon->lineCount, c);
        stroke(s, icon->head, 3, c);
    }
}

// Cuts to fit and adds "..". Returns what did not fit when it can break at a space or hyphen.
std::string fit(LGFX_Sprite& s, std::string text, int width, std::string* rest) {
    if (s.textWidth(text.c_str()) <= width) return text;
    if (rest) {
        for (auto at = text.find_last_of(" -"); at != std::string::npos && at > 0; at = text.find_last_of(" -", at - 1)) {
            const auto first = text.substr(0, at + (text[at] == '-')); // keep the hyphen, drop the space
            if (s.textWidth(first.c_str()) <= width) {
                *rest = text.substr(at + 1);
                return first;
            }
        }
    }
    while (!text.empty() && s.textWidth((text + "..").c_str()) > width) text.pop_back();
    return text + "..";
}

// "Calicut-Malappuram-Palakkad Highway NH966" -> "NH966 Calicut-..." so the number on the road signs is never cut off
std::string numberFirst(const std::string& road) {
    const auto at = road.rfind(' ');
    if (at == std::string::npos || !isdigit(static_cast<unsigned char>(road.back())) || !isupper(static_cast<unsigned char>(road[at + 1]))) return road;
    return road.substr(at + 1) + " " + road.substr(0, at);
}

uint32_t alertColour(const Alert& a) { return a.kind == AlertKind::Call ? GREEN : a.kind == AlertKind::MissedCall ? RED : a.kind == AlertKind::Reminder ? AMBER : CYAN; }

std::string alertTitle(const Alert& a) {
    if (a.kind == AlertKind::Call) return "Incoming call";
    if (a.kind == AlertKind::MissedCall) return "Missed call";
    if (a.kind == AlertKind::Reminder) return "Reminder";
    return *a.app ? a.app : "New message";
}

void prepare(LGFX_Sprite& s) {
    s.fillScreen(BLACK);
    s.setTextDatum(lgfx::middle_center);
}
} // namespace

std::string distanceText(int metres) {
    char t[16];
    if (metres >= 1000) snprintf(t, sizeof t, "%.1f km", metres / 1000.0);
    else snprintf(t, sizeof t, "%d m", (std::max(0, metres) + 5) / 10 * 10);
    return t;
}

void drawNav(LGFX_Sprite& s, const NavMessage& m, bool stale, const Alert* banner) {
    prepare(s);
    const bool off = m.turn == "off-route", arrived = m.turn == "arrive" && m.metres < 20;
    const uint32_t main = stale ? GREY : off ? AMBER : arrived ? GREEN : CYAN;

    // Edge ring fills up over the last 300 m
    s.fillArc(119, 119, 113, 118, 0, 360, DIM);
    if (!off && !stale && m.metres < 300) s.fillArc(119, 119, 113, 118, 270, 270 + 360 * (300 - std::max(0, m.metres)) / 300.0f, main);

    drawIcon(s, m, main);

    s.setFont(&fonts::FreeSansBold24pt7b);
    s.setTextColor(WHITE);
    s.drawString(arrived ? "Arrived" : m.metres < 10 ? "Now" : distanceText(m.metres).c_str(), 120, 146);

    s.setFont(&fonts::FreeSansBold9pt7b);
    s.setTextColor(stale ? AMBER : WHITE);
    if (banner) {
        s.setTextColor(alertColour(*banner));
        s.drawString(fit(s, alertTitle(*banner), ROW1, nullptr).c_str(), 120, 177);
        s.setTextColor(WHITE);
        s.drawString(fit(s, banner->name, ROW2, nullptr).c_str(), 120, 196);
        return;
    }
    std::string rest;
    const auto road = stale ? std::string("No update from phone") : off ? std::string("to the route") : m.road;
    const auto shown = s.textWidth(road.c_str()) > ROW1 ? numberFirst(road) : road;
    s.drawString(fit(s, shown, ROW1, &rest).c_str(), 120, 177);
    if (!rest.empty()) s.drawString(fit(s, rest, ROW2, nullptr).c_str(), 120, 196);
    if (!arrived && !stale) {
        s.setFont(&fonts::FreeSans9pt7b);
        s.setTextColor(GREY);
        char t[32];
        snprintf(t, sizeof t, "%d min  %s", std::max(1, m.minutes), distanceText(m.remaining).c_str());
        s.drawString(t, 120, 215);
    }
}

void drawAlert(LGFX_Sprite& s, const Alert& a, const NavMessage* next) {
    prepare(s);
    const auto c = alertColour(a);
    s.fillArc(119, 119, 113, 118, 0, 360, a.kind == AlertKind::Call ? c : DIM);

    if (a.kind == AlertKind::Call || a.kind == AlertKind::MissedCall) { // handset
        s.fillArc(146, 34, 44, 57, 95, 175, c);
        s.drawWideLine(98, 38, 103, 46, 9, c);
        s.drawWideLine(134, 74, 142, 79, 9, c);
    } else if (a.kind == AlertKind::Reminder) { // clock
        s.fillArc(120, 60, 25, 31, 0, 360, c);
        s.drawWideLine(120, 60, 120, 44, 2.5f, c);
        s.drawWideLine(120, 60, 131, 66, 2.5f, c);
    } else { // envelope
        s.fillRoundRect(84, 36, 72, 50, 7, c);
        s.drawWideLine(89, 42, 120, 65, 2, BLACK);
        s.drawWideLine(151, 42, 120, 65, 2, BLACK);
    }

    s.setFont(&fonts::FreeSansBold9pt7b);
    s.setTextColor(c);
    s.drawString(fit(s, alertTitle(a), 200, nullptr).c_str(), 120, 108);

    s.setTextColor(WHITE);
    s.setFont(&fonts::FreeSansBold18pt7b);
    std::string name = a.name, rest;
    if (s.textWidth(name.c_str()) > 208) s.setFont(&fonts::FreeSansBold12pt7b);
    const auto first = fit(s, name, 208, &rest);
    s.drawString(first.c_str(), 120, 138);
    if (!rest.empty()) s.drawString(fit(s, rest, 190, nullptr).c_str(), 120, 163);

    if (next) {
        s.setFont(&fonts::FreeSans9pt7b);
        s.setTextColor(GREY);
        s.drawString(("Turn in " + distanceText(next->metres)).c_str(), 120, 198);
    }
}

void drawStatus(LGFX_Sprite& s, const char* title, const char* line1, const char* line2) {
    prepare(s);
    s.fillArc(119, 119, 113, 118, 0, 360, DIM);
    s.fillTriangle(120, 38, 98, 88, 120, 77, CYAN);
    s.fillTriangle(120, 38, 142, 88, 120, 77, CYAN);
    s.setFont(&fonts::FreeSansBold12pt7b);
    s.setTextColor(WHITE);
    s.drawString(title, 120, 120);
    s.setFont(&fonts::FreeSans9pt7b);
    s.setTextColor(GREY);
    s.drawString(line1, 120, 152);
    s.drawString(line2, 120, 174);
}
