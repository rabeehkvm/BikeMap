#pragma once
#include "Alerts.h"
#ifdef ARDUINO
#define LGFX_USE_V1
#endif
#include <LovyanGFX.hpp>

// Draws to a 240x240 sprite, so the same code also runs on a PC (see test_pc).
// "banner" shows a call or message in the road name's place, so a close turn stays visible.
void drawNav(LGFX_Sprite& s, const NavMessage& m, bool stale, const Alert* banner = nullptr);
// "next" is the coming turn, or nullptr when there is no trip.
void drawAlert(LGFX_Sprite& s, const Alert& a, const NavMessage* next);
void drawStatus(LGFX_Sprite& s, const char* title, const char* line1, const char* line2);
std::string distanceText(int metres);
